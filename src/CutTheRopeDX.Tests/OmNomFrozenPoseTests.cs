using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using CutTheRopeDX.Framework.Helpers;
using CutTheRopeDX.Framework.Visual;
using CutTheRopeDX.GameMain;

using Xunit;

namespace CutTheRopeDX.Tests
{
    /// <summary>
    /// Guards the frozen Om Nom poses the picker shows: each must equal what a live target shows when stopped at the
    /// same frame. Logic only; how they look on screen is checked by eye.
    /// </summary>
    public sealed class OmNomFrozenPoseTests
    {
        /// <summary>The frame the picker freezes its previews at.</summary>
        private const int Frame = 14;

        [Fact]
        public void EveryFrozenPoseMatchesTheLiveTarget()
        {
            _ = HeadlessGame.Boot();
            foreach (OmNomSkinDefinition skin in OmNomSkinRegistry.XmlSkins)
            {
                TargetAnimationState state = CandySelectionView.GetStaticXmlPreviewState(skin);
                FlashXmlTargetAnimationBackend live = new(skin);
                live.Initialize(null);
                live.Play(state);
                live.SkipCurrentTimelineFrames(Frame);

                List<string> expected = VisibleParts(live.TargetObject);
                Assert.NotEmpty(expected);
                Assert.Equal(expected, VisibleParts(FlashXmlTargetAnimationBackend.CreateFrozenPose(skin, state, Frame)));
            }
        }

        [Fact]
        public void AFrozenPoseKeepsOnlyThePartsItShows()
        {
            _ = HeadlessGame.Boot();
            foreach (OmNomSkinDefinition skin in OmNomSkinRegistry.XmlSkins)
            {
                GameObject pose = FlashXmlTargetAnimationBackend.CreateFrozenPose(
                    skin, CandySelectionView.GetStaticXmlPreviewState(skin), Frame);

                Assert.False(pose.updateable);
                Assert.All(pose.GetChilds().Values, part => Assert.True(part.visible));
            }
        }

        /// <summary>Everything drawing reads from the root and each visible part, in draw order.</summary>
        private static List<string> VisibleParts(GameObject root)
        {
            return
            [
                Describe(root),
                .. root.GetChilds().OrderBy(c => c.Key).Where(c => c.Value.visible).Select(c => Describe((Image)c.Value)),
            ];
        }

        private static string Describe(Image e)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"{e.quadToDraw} pos {e.x:R},{e.y:R} size {e.width},{e.height} scale {e.scaleX:R},{e.scaleY:R} "
                + $"rot {e.rotation:R} @ {e.rotationCenterX:R},{e.rotationCenterY:R} skew {e.skewX:R},{e.skewY:R} "
                + $"translate {e.translateX:R},{e.translateY:R} anchor {e.anchor}/{e.parentAnchor} "
                + $"{e.useCustomAnchor} {e.customAnchorX:R},{e.customAnchorY:R} blend {e.blendingMode} "
                + $"color {e.color.RedColor:R},{e.color.GreenColor:R},{e.color.BlueColor:R},{e.color.AlphaChannel:R}");
        }
    }
}
