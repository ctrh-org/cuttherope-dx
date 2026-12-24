using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using CutTheRopeDX.GameMain;
using CutTheRopeDX.Helpers;

using Xunit;

namespace CutTheRopeDX.Tests
{
    /// <summary>
    /// Guards the size of parsed animations. They stay cached for the whole run and hold hundreds of thousands of
    /// small records, so an object per keyframe or a fresh string per action costs tens of megabytes.
    /// </summary>
    public sealed class FlashXmlImporterMemoryTests
    {
        [Theory]
        [InlineData(typeof(FlashXmlFloat1KeyFrame))]
        [InlineData(typeof(FlashXmlFloat2KeyFrame))]
        [InlineData(typeof(FlashXmlFloat4KeyFrame))]
        [InlineData(typeof(FlashXmlActionGroupKeyFrame))]
        [InlineData(typeof(FlashXmlActionCommand))]
        public void RecordsAreStoredInline(Type record)
        {
            Assert.True(record.IsValueType);
        }

        [Fact]
        public void TracksHaveNoSpareCapacity()
        {
            // An array is exactly as long as its track; a list grown by adding is up to twice that.
            foreach (FlashXmlTimelineDefinition timeline in DailyTimelines())
            {
                _ = Assert.IsType<FlashXmlFloat2KeyFrame[]>(timeline.PositionKeyFrames);
                _ = Assert.IsType<FlashXmlFloat2KeyFrame[]>(timeline.ScaleKeyFrames);
                _ = Assert.IsType<FlashXmlFloat1KeyFrame[]>(timeline.RotationKeyFrames);
                _ = Assert.IsType<FlashXmlFloat2KeyFrame[]>(timeline.SkewKeyFrames);
                _ = Assert.IsType<FlashXmlFloat4KeyFrame[]>(timeline.ColorKeyFrames);
                _ = Assert.IsType<FlashXmlActionGroupKeyFrame[]>(timeline.ActionKeyFrames);
            }
        }

        [Fact]
        public void EqualActionTextIsOneString()
        {
            HashSet<string> texts = new(ReferenceEqualityComparer.Instance);
            foreach (FlashXmlActionCommand command in DailyTimelines()
                .SelectMany(t => t.ActionKeyFrames).SelectMany(g => g.Actions))
            {
                _ = texts.Add(command.Command);
                _ = texts.Add(command.Target);
                _ = texts.Add(command.Param1);
                _ = texts.Add(command.Param2);
            }

            Assert.NotEmpty(texts);
            Assert.Equal(texts.Distinct(StringComparer.Ordinal).Count(), texts.Count);
        }

        [Fact]
        public void ParsingLeavesLittleGarbage()
        {
            // The browser never gives memory back once its heap has grown, so what parsing throws away counts too.
            // The budget is a little over what the result itself takes.
            _ = HeadlessGame.Boot();
            string path = OmNomSkinRegistry.XmlSkins.Single(s => s.Id == "OM_NOM_DAILY").AnimationXmlPath;
            using Stream xml = ContentPaths.OpenStream(path);
            _ = FlashXmlFileParser.Parse(xml);
            xml.Position = 0;

            long before = GC.GetAllocatedBytesForCurrentThread();
            FlashXmlAnimationDefinition definition = FlashXmlFileParser.Parse(xml);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.NotEmpty(definition.Parts);
            Assert.True(allocated < 4 * xml.Length, $"{allocated:N0} bytes allocated for {xml.Length:N0} bytes of XML");
        }

        private static IEnumerable<FlashXmlTimelineDefinition> DailyTimelines()
        {
            _ = HeadlessGame.Boot();
            OmNomSkinDefinition daily = OmNomSkinRegistry.XmlSkins.Single(s => s.Id == "OM_NOM_DAILY");
            return FlashXmlImporter.ParseFile(daily.AnimationXmlPath).Parts.SelectMany(p => p.Timelines.Values);
        }
    }
}
