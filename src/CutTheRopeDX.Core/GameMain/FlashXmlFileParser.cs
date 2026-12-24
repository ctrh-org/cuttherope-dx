using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

using static CutTheRopeDX.Helpers.ParsingHelpers;

namespace CutTheRopeDX.GameMain
{
    /// <summary>
    /// Reads one Flash XML animation export as a stream. Track text goes through one reused buffer and is parsed in
    /// place, so little is allocated beyond the result: the browser's heap never shrinks after a peak.
    /// </summary>
    internal sealed class FlashXmlFileParser
    {
        /// <summary>
        /// Time offset threshold used to decide when action tokens belong to the same keyframe group.
        /// </summary>
        private const float GroupEpsilon = 0.0001f;

        /// <summary>Number of leading fields an action token must have.</summary>
        private const int ActionFieldCount = 4;

        /// <summary>Reader settings that skip what the format gives no meaning to.</summary>
        private static readonly XmlReaderSettings readerSettings = new() { IgnoreComments = true, IgnoreWhitespace = true };

        /// <summary>Reader positioned on the node being parsed.</summary>
        private readonly XmlReader _xml;

        /// <summary>Text of the element being parsed; grows to the longest track in the file.</summary>
        private char[] _text = new char[4096];

        /// <summary>Action texts seen so far in the file, so that equal ones share a string.</summary>
        private readonly HashSet<string> _texts = new(StringComparer.Ordinal);

        /// <summary>Reused collector for single-value tracks.</summary>
        private readonly List<FlashXmlFloat1KeyFrame> _float1KeyFrames = [];

        /// <summary>Reused collector for two-value tracks.</summary>
        private readonly List<FlashXmlFloat2KeyFrame> _float2KeyFrames = [];

        /// <summary>Reused collector for four-value tracks.</summary>
        private readonly List<FlashXmlFloat4KeyFrame> _float4KeyFrames = [];

        /// <summary>Reused collector for the action groups of a track.</summary>
        private readonly List<FlashXmlActionGroupKeyFrame> _actionGroups = [];

        /// <summary>Reused collector for the actions of the current group.</summary>
        private readonly List<FlashXmlActionCommand> _actions = [];

        /// <summary>
        /// Initializes a parser over an open reader.
        /// </summary>
        /// <param name="xml">Reader at the start of the document.</param>
        private FlashXmlFileParser(XmlReader xml)
        {
            _xml = xml;
        }

        /// <summary>
        /// Parses a Flash XML animation export.
        /// </summary>
        /// <param name="stream">Stream holding the XML document.</param>
        /// <returns>The parsed animation definition.</returns>
        internal static FlashXmlAnimationDefinition Parse(Stream stream)
        {
            using XmlReader xml = XmlReader.Create(stream, readerSettings);
            return new FlashXmlFileParser(xml).ParseRoot();
        }

        /// <summary>
        /// Parses the document's root element.
        /// </summary>
        /// <returns>The parsed animation definition.</returns>
        private FlashXmlAnimationDefinition ParseRoot()
        {
            _ = _xml.MoveToContent();
            if (_xml.LocalName != "FlashAnimation")
            {
                throw new InvalidOperationException($"Unexpected root element '{_xml.LocalName}'.");
            }

            float stageWidth = ParseFloatOrZero(_xml.GetAttribute("width"));
            float stageHeight = ParseFloatOrZero(_xml.GetAttribute("height"));
            string textureResourceName = ResolveTextureResourceName(_xml.GetAttribute("src"), "animation");
            List<FlashXmlPartDefinition> parts = [];
            Dictionary<int, float> rootTimelines = [];
            Dictionary<int, FlashXmlRootTimelineDefinition> rootTimelineDefinitions = [];

            int depth = _xml.Depth;
            bool isEmpty = _xml.IsEmptyElement;
            while (!isEmpty && ReadChild(depth))
            {
                switch (_xml.LocalName)
                {
                    case "Image":
                        parts.Add(ParseImage());
                        break;
                    case "Timeline":
                        FlashXmlRootTimelineDefinition timeline = ParseRootTimeline();
                        rootTimelines[timeline.Id] = timeline.DurationSeconds;
                        rootTimelineDefinitions[timeline.Id] = timeline;
                        break;
                    default:
                        break;
                }
            }

            return new FlashXmlAnimationDefinition
            {
                StageWidth = stageWidth,
                StageHeight = stageHeight,
                TextureResourceName = textureResourceName,
                Parts = parts,
                RootTimelines = rootTimelines,
                RootTimelineDefinitions = rootTimelineDefinitions
            };
        }

        /// <summary>
        /// Moves to the next element directly inside the one at a depth.
        /// </summary>
        /// <param name="parentDepth">Depth of the enclosing element.</param>
        /// <returns><see langword="true"/> on a child; <see langword="false"/> at the enclosing element's end.</returns>
        private bool ReadChild(int parentDepth)
        {
            while (_xml.Read() && _xml.Depth > parentDepth)
            {
                if (_xml.NodeType == XmlNodeType.Element && _xml.Depth == parentDepth + 1)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Reads the text inside the current element, moving to the element's end.
        /// </summary>
        /// <returns>The text, valid until the next call.</returns>
        private ReadOnlySpan<char> ReadText()
        {
            int length = 0;
            int depth = _xml.Depth;
            bool isEmpty = _xml.IsEmptyElement;
            while (!isEmpty && _xml.Read() && _xml.Depth > depth)
            {
                if (_xml.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA))
                {
                    continue;
                }

                int read;
                while ((read = _xml.ReadValueChunk(_text, length, _text.Length - length)) > 0)
                {
                    length += read;
                    if (length == _text.Length)
                    {
                        Array.Resize(ref _text, length * 2);
                    }
                }
            }

            return _text.AsSpan(0, length);
        }

        /// <summary>
        /// Parses a root timeline element.
        /// </summary>
        /// <returns>The parsed root timeline.</returns>
        private FlashXmlRootTimelineDefinition ParseRootTimeline()
        {
            int id = ParseIntOrZero(_xml.GetAttribute("ID"));
            FlashXmlActionGroupKeyFrame[] actionKeyFrames = [];

            int depth = _xml.Depth;
            bool isEmpty = _xml.IsEmptyElement;
            while (!isEmpty && ReadChild(depth))
            {
                if (_xml.LocalName == "Action")
                {
                    actionKeyFrames = ParseActionTrack(ReadText());
                }
            }

            float duration = 0f;
            foreach (FlashXmlActionGroupKeyFrame keyFrame in actionKeyFrames)
            {
                duration += keyFrame.TimeOffset;
            }

            return new FlashXmlRootTimelineDefinition
            {
                Id = id,
                DurationSeconds = duration,
                ActionKeyFrames = actionKeyFrames
            };
        }

        /// <summary>
        /// Parses an image element into a part definition.
        /// </summary>
        /// <returns>The parsed image part definition.</returns>
        private FlashXmlPartDefinition ParseImage()
        {
            string name = _xml.GetAttribute("name") ?? string.Empty;
            string textureResourceName = ResolveTextureResourceName(_xml.GetAttribute("src"), "image");
            int quadToDraw = ParseIntOrZero(_xml.GetAttribute("quadToDraw"));
            float anchorX = ParseFloatOrZero(_xml.GetAttribute("anchorX"));
            float anchorY = ParseFloatOrZero(_xml.GetAttribute("anchorY"));
            float rotationCenterX = ParseFloatOrZero(_xml.GetAttribute("rotationCenterX"));
            float rotationCenterY = ParseFloatOrZero(_xml.GetAttribute("rotationCenterY"));
            Dictionary<int, FlashXmlTimelineDefinition> timelines = [];
            int[] emptyTimelineIds = [];

            int depth = _xml.Depth;
            bool isEmpty = _xml.IsEmptyElement;
            while (!isEmpty && ReadChild(depth))
            {
                switch (_xml.LocalName)
                {
                    case "Timeline":
                        FlashXmlTimelineDefinition timeline = ParseImageTimeline();
                        timelines[timeline.Id] = timeline;
                        break;
                    case "EmptyTimelines":
                        emptyTimelineIds = ParseEmptyTimelineIds(ReadText());
                        break;
                    default:
                        break;
                }
            }

            return new FlashXmlPartDefinition
            {
                Name = name,
                TextureResourceName = textureResourceName,
                QuadToDraw = quadToDraw,
                AnchorX = anchorX,
                AnchorY = anchorY,
                RotationCenterX = rotationCenterX,
                RotationCenterY = rotationCenterY,
                Timelines = timelines,
                EmptyTimelineIds = emptyTimelineIds
            };
        }

        /// <summary>
        /// Parses an image timeline element into per-track keyframes.
        /// </summary>
        /// <returns>The parsed image timeline definition.</returns>
        private FlashXmlTimelineDefinition ParseImageTimeline()
        {
            int id = ParseIntOrZero(_xml.GetAttribute("ID"));
            FlashXmlFloat2KeyFrame[] position = [];
            FlashXmlFloat2KeyFrame[] scale = [];
            FlashXmlFloat1KeyFrame[] rotation = [];
            FlashXmlFloat2KeyFrame[] skew = [];
            FlashXmlFloat4KeyFrame[] color = [];
            FlashXmlActionGroupKeyFrame[] action = [];

            int depth = _xml.Depth;
            bool isEmpty = _xml.IsEmptyElement;
            while (!isEmpty && ReadChild(depth))
            {
                switch (_xml.LocalName)
                {
                    case "Pos":
                        position = ParseFloat2Track(ReadText());
                        break;
                    case "Scale":
                        scale = ParseFloat2Track(ReadText());
                        break;
                    case "Rot":
                        rotation = ParseFloat1Track(ReadText());
                        break;
                    case "Skew":
                        skew = ParseFloat2Track(ReadText());
                        break;
                    case "Color":
                        color = ParseFloat4Track(ReadText());
                        break;
                    case "Action":
                        action = ParseActionTrack(ReadText());
                        break;
                    default:
                        break;
                }
            }

            return new FlashXmlTimelineDefinition
            {
                Id = id,
                PositionKeyFrames = position,
                ScaleKeyFrames = scale,
                RotationKeyFrames = rotation,
                SkewKeyFrames = skew,
                ColorKeyFrames = color,
                ActionKeyFrames = action
            };
        }

        /// <summary>
        /// Resolves and validates a texture resource name exported by Flash XML.
        /// </summary>
        /// <param name="rawSourceId">Raw source identifier from the XML attribute.</param>
        /// <param name="sourceKind">Source kind used in error messages.</param>
        /// <returns>The validated texture resource name.</returns>
        private static string ResolveTextureResourceName(string rawSourceId, string sourceKind)
        {
            return string.IsNullOrWhiteSpace(rawSourceId)
                ? throw new InvalidOperationException($"Flash XML {sourceKind} src is missing.")
                : Resources.IsImage(rawSourceId)
                ? rawSourceId
                : throw new InvalidOperationException($"Unsupported Flash XML {sourceKind} src '{rawSourceId}'.");
        }

        /// <summary>
        /// Parses the semicolon-separated list of exported empty timeline IDs.
        /// </summary>
        /// <param name="text">Text of the element.</param>
        /// <returns>The parsed timeline IDs.</returns>
        private static int[] ParseEmptyTimelineIds(ReadOnlySpan<char> text)
        {
            List<int> timelineIds = [];
            while (TryReadToken(ref text, ';', out ReadOnlySpan<char> token))
            {
                timelineIds.Add(ParseIntOrZero(token));
            }

            return [.. timelineIds];
        }

        /// <summary>
        /// Parses a single-value track into keyframes.
        /// </summary>
        /// <param name="track">Track text.</param>
        /// <returns>The parsed keyframes.</returns>
        private FlashXmlFloat1KeyFrame[] ParseFloat1Track(ReadOnlySpan<char> track)
        {
            _float1KeyFrames.Clear();
            while (TryReadKeyFrame(ref track, out KeyFrameText keyFrame))
            {
                _float1KeyFrames.Add(new FlashXmlFloat1KeyFrame
                {
                    Value = ParseFloatOrZero(keyFrame.Payload),
                    Interpolation = keyFrame.Interpolation,
                    TimeOffset = keyFrame.TimeOffset
                });
            }

            return [.. _float1KeyFrames];
        }

        /// <summary>
        /// Parses a two-value track into keyframes, skipping tokens with another number of values.
        /// </summary>
        /// <param name="track">Track text.</param>
        /// <returns>The parsed keyframes.</returns>
        private FlashXmlFloat2KeyFrame[] ParseFloat2Track(ReadOnlySpan<char> track)
        {
            _float2KeyFrames.Clear();
            Span<float> values = stackalloc float[2];
            while (TryReadKeyFrame(ref track, out KeyFrameText keyFrame))
            {
                if (TryParseFloats(keyFrame.Payload, values))
                {
                    _float2KeyFrames.Add(new FlashXmlFloat2KeyFrame
                    {
                        X = values[0],
                        Y = values[1],
                        Interpolation = keyFrame.Interpolation,
                        TimeOffset = keyFrame.TimeOffset
                    });
                }
            }

            return [.. _float2KeyFrames];
        }

        /// <summary>
        /// Parses a four-value track into keyframes, skipping tokens with another number of values.
        /// </summary>
        /// <param name="track">Track text.</param>
        /// <returns>The parsed keyframes.</returns>
        private FlashXmlFloat4KeyFrame[] ParseFloat4Track(ReadOnlySpan<char> track)
        {
            _float4KeyFrames.Clear();
            Span<float> values = stackalloc float[4];
            while (TryReadKeyFrame(ref track, out KeyFrameText keyFrame))
            {
                if (TryParseFloats(keyFrame.Payload, values))
                {
                    _float4KeyFrames.Add(new FlashXmlFloat4KeyFrame
                    {
                        A = values[0],
                        B = values[1],
                        C = values[2],
                        D = values[3],
                        Interpolation = keyFrame.Interpolation,
                        TimeOffset = keyFrame.TimeOffset
                    });
                }
            }

            return [.. _float4KeyFrames];
        }

        /// <summary>
        /// Parses an action track, grouping the actions that belong to the same keyframe.
        /// </summary>
        /// <param name="track">Track text.</param>
        /// <returns>The parsed action keyframe groups.</returns>
        private FlashXmlActionGroupKeyFrame[] ParseActionTrack(ReadOnlySpan<char> track)
        {
            _actionGroups.Clear();
            _actions.Clear();
            int interpolation = 0;
            float timeOffset = 0f;

            // One range more than needed: the last takes whatever fields follow.
            Span<Range> fields = stackalloc Range[ActionFieldCount + 1];
            while (TryReadKeyFrame(ref track, out KeyFrameText keyFrame))
            {
                ReadOnlySpan<char> payload = keyFrame.Payload;
                if (payload.Split(fields, ',', StringSplitOptions.TrimEntries) < ActionFieldCount)
                {
                    continue;
                }

                // Flash action export encodes one keyframe as:
                // first action has the keyframe delay, following actions use @0.
                // Start a new group only when we see a positive delay token.
                if (_actions.Count == 0 || keyFrame.TimeOffset > GroupEpsilon)
                {
                    FinishActionGroup(interpolation, timeOffset);
                    interpolation = keyFrame.Interpolation;
                    timeOffset = keyFrame.TimeOffset;
                }

                _actions.Add(new FlashXmlActionCommand
                {
                    Command = Share(payload[fields[0]]),
                    Target = Share(payload[fields[1]]),
                    Param1 = Share(payload[fields[2]]),
                    Param2 = Share(payload[fields[3]])
                });
            }

            FinishActionGroup(interpolation, timeOffset);
            return [.. _actionGroups];
        }

        /// <summary>
        /// Moves the collected actions, if any, into a finished group.
        /// </summary>
        /// <param name="interpolation">Flash interpolation code of the group's keyframe.</param>
        /// <param name="timeOffset">Delay of the group's keyframe from the previous one, in seconds.</param>
        private void FinishActionGroup(int interpolation, float timeOffset)
        {
            if (_actions.Count == 0)
            {
                return;
            }

            FlashXmlActionCommand[] actions = [.. _actions];
            _actionGroups.Add(new FlashXmlActionGroupKeyFrame
            {
                Interpolation = interpolation,
                TimeOffset = timeOffset,
                Actions = actions
            });
            _actions.Clear();
        }

        /// <summary>
        /// Gets the one string held for a text, so that repeated action texts are allocated once.
        /// </summary>
        /// <param name="text">Text to look up.</param>
        /// <returns>The shared string.</returns>
        private string Share(ReadOnlySpan<char> text)
        {
            if (_texts.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(text, out string shared))
            {
                return shared;
            }

            shared = text.ToString();
            _ = _texts.Add(shared);
            return shared;
        }

        /// <summary>
        /// Takes the next token that is not blank off the front of a text.
        /// </summary>
        /// <param name="rest">Text left to read; advanced past the token.</param>
        /// <param name="separator">Character between tokens.</param>
        /// <param name="token">The token, without surrounding whitespace.</param>
        /// <returns><see langword="false"/> when no token is left.</returns>
        private static bool TryReadToken(ref ReadOnlySpan<char> rest, char separator, out ReadOnlySpan<char> token)
        {
            while (!rest.IsEmpty)
            {
                int end = rest.IndexOf(separator);
                token = (end < 0 ? rest : rest[..end]).Trim();
                rest = end < 0 ? [] : rest[(end + 1)..];
                if (!token.IsEmpty)
                {
                    return true;
                }
            }

            token = [];
            return false;
        }

        /// <summary>
        /// Takes the next keyframe, written <c>payload(interpolation)@time</c>, off the front of a track.
        /// </summary>
        /// <param name="track">Track text left to read; advanced past the keyframe.</param>
        /// <param name="keyFrame">The keyframe's parts.</param>
        /// <returns><see langword="false"/> when no keyframe is left.</returns>
        private static bool TryReadKeyFrame(ref ReadOnlySpan<char> track, out KeyFrameText keyFrame)
        {
            if (!TryReadToken(ref track, '+', out ReadOnlySpan<char> token))
            {
                keyFrame = default;
                return false;
            }

            int interpolationStart = token.LastIndexOf('(');
            int interpolationEnd = token.LastIndexOf(")@", StringComparison.Ordinal);
            if (interpolationStart < 0 || interpolationEnd <= interpolationStart)
            {
                throw new FormatException($"Invalid keyframe token: '{token}'.");
            }

            keyFrame = new KeyFrameText(
                token[..interpolationStart],
                ParseIntOrZero(token[(interpolationStart + 1)..interpolationEnd]),
                ParseFloatOrZero(token[(interpolationEnd + 2)..]));
            return true;
        }

        /// <summary>
        /// Parses comma-separated numbers when there are exactly as many as wanted.
        /// </summary>
        /// <param name="text">Text to parse.</param>
        /// <param name="values">Receives the numbers; its length is the number wanted.</param>
        /// <returns><see langword="true"/> when the text held that many values.</returns>
        private static bool TryParseFloats(ReadOnlySpan<char> text, Span<float> values)
        {
            if (text.Count(',') != values.Length - 1)
            {
                return false;
            }

            for (int i = 0; i < values.Length; i++)
            {
                int end = text.IndexOf(',');
                values[i] = ParseFloatOrZero(end < 0 ? text : text[..end]);
                text = end < 0 ? [] : text[(end + 1)..];
            }

            return true;
        }

        /// <summary>
        /// Payload, interpolation, and timing of one keyframe in a track's text.
        /// </summary>
        /// <param name="payload">Text before the interpolation marker.</param>
        /// <param name="interpolation">Flash interpolation code.</param>
        /// <param name="timeOffset">Delay from the previous keyframe in seconds.</param>
        private readonly ref struct KeyFrameText(ReadOnlySpan<char> payload, int interpolation, float timeOffset)
        {
            /// <summary>Text before the interpolation marker.</summary>
            public ReadOnlySpan<char> Payload { get; } = payload;

            /// <summary>Flash interpolation code.</summary>
            public int Interpolation { get; } = interpolation;

            /// <summary>Delay from the previous keyframe in seconds.</summary>
            public float TimeOffset { get; } = timeOffset;
        }
    }
}
