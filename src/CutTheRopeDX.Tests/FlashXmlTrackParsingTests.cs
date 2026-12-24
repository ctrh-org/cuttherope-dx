using System;
using System.Linq;
using System.Text;

using CutTheRopeDX.Framework.Platform;
using CutTheRopeDX.GameMain;

using Xunit;

namespace CutTheRopeDX.Tests
{
    /// <summary>
    /// Pins how the track text of Flash XML exports is read, including the malformed input it tolerates.
    /// </summary>
    public sealed class FlashXmlTrackParsingTests
    {
        private sealed class OneFileStore(string xml) : IContentStore
        {
            public byte[] Read(string relativePath)
            {
                return Encoding.UTF8.GetBytes(xml);
            }
        }

        private static FlashXmlAnimationDefinition Parse(string children)
        {
            IContentStore previous = PlatformServices.Content;
            PlatformServices.Content = new OneFileStore(
                $"<FlashAnimation width='550' height='400' src='zeptolab_logo_anim'>{children}</FlashAnimation>");
            try
            {
                // A fresh path each time: parsed files are cached by path.
                return FlashXmlImporter.ParseFile($"/content/images/animations/{Guid.NewGuid():N}.xml");
            }
            finally
            {
                PlatformServices.Content = previous;
            }
        }

        private static FlashXmlPartDefinition ParsePart(string children)
        {
            return Assert.Single(Parse($"<Image name='a' src='zeptolab_logo_anim' quadToDraw='3'>{children}</Image>").Parts);
        }

        private static FlashXmlTimelineDefinition ParseTimeline(string tracks)
        {
            return ParsePart($"<Timeline ID='7'>{tracks}</Timeline>").Timelines[7];
        }

        [Fact]
        public void ReadsEveryTrack()
        {
            FlashXmlTimelineDefinition timeline = ParseTimeline(
                "<Pos>1.5,-2(1)@0+3,4(6)@0.25</Pos><Scale>1,2(0)@0</Scale><Rot>-90.5(2)@0.5</Rot>"
                + "<Skew>5,6(3)@0</Skew><Color>0.1,0.2,0.3,1(0)@0</Color>");

            Assert.Equal(7, timeline.Id);
            Assert.Equal(
                [
                    new FlashXmlFloat2KeyFrame { X = 1.5f, Y = -2f, Interpolation = 1 },
                    new FlashXmlFloat2KeyFrame { X = 3f, Y = 4f, Interpolation = 6, TimeOffset = 0.25f },
                ],
                timeline.PositionKeyFrames);
            Assert.Equal([new FlashXmlFloat2KeyFrame { X = 1f, Y = 2f }], timeline.ScaleKeyFrames);
            Assert.Equal(
                [new FlashXmlFloat1KeyFrame { Value = -90.5f, Interpolation = 2, TimeOffset = 0.5f }],
                timeline.RotationKeyFrames);
            Assert.Equal([new FlashXmlFloat2KeyFrame { X = 5f, Y = 6f, Interpolation = 3 }], timeline.SkewKeyFrames);
            Assert.Equal(
                [new FlashXmlFloat4KeyFrame { A = 0.1f, B = 0.2f, C = 0.3f, D = 1f }], timeline.ColorKeyFrames);
            Assert.Empty(timeline.ActionKeyFrames);
        }

        [Fact]
        public void ToleratesSpacesEmptyTokensAndComments()
        {
            FlashXmlTimelineDefinition timeline = ParseTimeline(
                "<Pos>\n 1 , 2 (1)@0 + + 3,4(1)@1 <!-- note --> + 5,6(1)@2\n</Pos><Rot>  </Rot><Scale />");

            Assert.Equal([1f, 3f, 5f], timeline.PositionKeyFrames.Select(k => k.X));
            Assert.Equal([2f, 4f, 6f], timeline.PositionKeyFrames.Select(k => k.Y));
            Assert.Empty(timeline.RotationKeyFrames);
            Assert.Empty(timeline.ScaleKeyFrames);
        }

        [Fact]
        public void SkipsKeyFramesWithTheWrongNumberOfValues()
        {
            FlashXmlTimelineDefinition timeline = ParseTimeline(
                "<Pos>1(0)@0+1,2(0)@0+1,2,3(0)@0</Pos><Color>1,1,1(0)@0+1,1,1,1,1(0)@0</Color>");

            _ = Assert.Single(timeline.PositionKeyFrames);
            Assert.Empty(timeline.ColorKeyFrames);
        }

        [Fact]
        public void ReadsUnparseableNumbersAsZero()
        {
            FlashXmlFloat2KeyFrame frame = Assert.Single(ParseTimeline("<Pos>x,2(y)@z</Pos>").PositionKeyFrames);

            Assert.Equal(new FlashXmlFloat2KeyFrame { Y = 2f }, frame);
        }

        [Fact]
        public void RejectsATokenWithoutTiming()
        {
            _ = Assert.Throws<FormatException>(() => ParseTimeline("<Pos>1,2</Pos>"));
        }

        [Fact]
        public void GroupsActionsUntilTheNextDelay()
        {
            FlashXmlTimelineDefinition timeline = ParseTimeline(
                "<Action>AC_SV,self,0,1(1)@0+AC_SDQ,self,12,0,extra(1)@0+AC_SV,self(1)@0+AC_SV,b,0,0(1)@0.5+AC_SV,c,0,0(1)@0</Action>");

            Assert.Equal([0f, 0.5f], timeline.ActionKeyFrames.Select(g => g.TimeOffset));
            Assert.Equal(
                [
                    new FlashXmlActionCommand { Command = "AC_SV", Target = "self", Param1 = "0", Param2 = "1" },
                    new FlashXmlActionCommand { Command = "AC_SDQ", Target = "self", Param1 = "12", Param2 = "0" },
                ],
                timeline.ActionKeyFrames[0].Actions);
            Assert.Equal(["b", "c"], timeline.ActionKeyFrames[1].Actions.Select(a => a.Target));
        }

        [Fact]
        public void ReadsTracksLongerThanAnyBuffer()
        {
            string track = string.Join('+', Enumerable.Range(0, 20000).Select(i => $"{i},{-i}(0)@0.1"));
            FlashXmlTimelineDefinition timeline = ParseTimeline($"<Pos>{track}</Pos><Rot>4(0)@0</Rot>");

            Assert.Equal(Enumerable.Range(0, 20000).Select(i => (float)i), timeline.PositionKeyFrames.Select(k => k.X));
            Assert.Equal(4f, Assert.Single(timeline.RotationKeyFrames).Value);
        }

        [Fact]
        public void ReadsRootAndEmptyTimelines()
        {
            FlashXmlAnimationDefinition definition = Parse(
                "<Image name='a' src='zeptolab_logo_anim'><EmptyTimelines>1; 2;;5</EmptyTimelines></Image>"
                + "<Timeline ID='3'><Action>AC_SV,self,0,1(1)@0.5+AC_SV,self,0,1(1)@1</Action></Timeline><Timeline ID='4'/>");

            Assert.Equal([1, 2, 5], Assert.Single(definition.Parts).EmptyTimelineIds);
            Assert.Equal(1.5f, definition.RootTimelines[3]);
            Assert.Equal(2, definition.RootTimelineDefinitions[3].ActionKeyFrames.Count);
            Assert.Equal(0f, definition.RootTimelines[4]);
        }

        [Fact]
        public void RejectsAnUnknownRoot()
        {
            IContentStore previous = PlatformServices.Content;
            PlatformServices.Content = new OneFileStore("<Other />");
            try
            {
                _ = Assert.Throws<InvalidOperationException>(
                    () => FlashXmlImporter.ParseFile($"/content/images/animations/{Guid.NewGuid():N}.xml"));
            }
            finally
            {
                PlatformServices.Content = previous;
            }
        }
    }
}
