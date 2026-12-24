using System;
using System.Collections.Generic;
using System.Linq;

using CutTheRopeDX.GameMain;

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

        private static IEnumerable<FlashXmlTimelineDefinition> DailyTimelines()
        {
            _ = HeadlessGame.Boot();
            OmNomSkinDefinition daily = OmNomSkinRegistry.XmlSkins.Single(s => s.Id == "OM_NOM_DAILY");
            return FlashXmlImporter.ParseFile(daily.AnimationXmlPath).Parts.SelectMany(p => p.Timelines.Values);
        }
    }
}
