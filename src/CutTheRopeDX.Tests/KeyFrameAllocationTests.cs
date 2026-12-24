using System;

using CutTheRopeDX.Framework.Visual;

using Xunit;

namespace CutTheRopeDX.Tests
{
    /// <summary>
    /// Keeps keyframes small. A Flash XML skin holds tens of thousands of them, and the Om Nom picker keeps
    /// dozens of skins alive at once, so a few extra objects per keyframe cost hundreds of megabytes there.
    /// </summary>
    public sealed class KeyFrameAllocationTests
    {
        [Fact]
        public void AKeyFrameIsTwoSmallObjects()
        {
            const int count = 1000;
            KeyFrame[] frames = new KeyFrame[count];
            frames[0] = KeyFrame.MakePos(0f, 0f, KeyFrame.TransitionType.FRAME_TRANSITION_LINEAR, 0f);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < count; i++)
            {
                frames[i] = KeyFrame.MakePos(i, i, KeyFrame.TransitionType.FRAME_TRANSITION_LINEAR, 0.1f);
            }

            long each = (GC.GetAllocatedBytesForCurrentThread() - before) / count;
            Assert.InRange(each, 1, 160);
            Assert.Equal(count - 1, frames[^1].value.pos.x);
        }
    }
}
