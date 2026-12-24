using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

using CutTheRopeDX.Framework.Core;
using CutTheRopeDX.Framework.Helpers;
using CutTheRopeDX.Framework.Visual;
using CutTheRopeDX.GameMain;

using Xunit;

namespace CutTheRopeDX.Tests
{
    /// <summary>
    /// Covers the Om Nom picker's preview window in the real menu: slots open as spinner shells, rows get a live
    /// preview as they near the visible ones, and keep it once built. Logic only; how the spinner
    /// and previews look is checked by eye.
    /// </summary>
    public sealed class OmNomPickerPreviewWindowTests
    {
        private const string SelectedKey = "PREFS_SELECTED_OMNOM";

        [Fact]
        public void TopOfTheGridGetsPreviewsAndTheBottomKeepsSpinners()
        {
            WithOmNomPicker(selected: 0, (window, slots) =>
            {
                Tick(60);

                Assert.True(HasPreview(slots[0]));
                Assert.True(HasSpinner(slots[^1]));
                Assert.False(HasPreview(slots[^1]));
            });
        }

        [Fact]
        public void ScrollingToTheBottomBuildsThereAndKeepsTheTop()
        {
            // The top skins are the heaviest to build, so a built preview stays rather than stalling the next
            // scroll back over it.
            WithOmNomPicker(selected: 0, (window, slots) =>
            {
                Tick(60);
                window.SetScroll(new Vector(0f, window.GetMaxScroll().Y));
                Tick(60);

                Assert.True(HasPreview(slots[^1]));
                Assert.True(HasPreview(slots[0]));
                Assert.False(HasSpinner(slots[0]));
            });
        }

        [Fact]
        public void EveryPreviewIsNearTheWindow()
        {
            WithOmNomPicker(selected: 0, (window, slots) =>
            {
                Tick(120);

                int built = slots.Count(HasPreview);
                Assert.InRange(built, 1, slots.Count - 1);
                Assert.All(slots, s => Assert.True(HasPreview(s) ^ HasSpinner(s)));
            });
        }

        [Fact]
        public void OpeningFillsTheTopRowFirst()
        {
            // The saved pick sits at the bottom, off screen, so nothing jumps the queue.
            WithOmNomPicker(selected: OmNomSkinRegistry.TotalSkinCount - 1, (window, slots) =>
            {
                Tick(1);

                Assert.True(HasPreview(slots[0]));
                Assert.Equal(1, slots.Count(HasPreview));
            });
        }

        [Fact]
        public void SelectingAShellBuildsItAtOnce()
        {
            WithOmNomPicker(selected: 0, (window, slots) =>
            {
                Tick(60);
                int last = slots.Count - 1;
                Assert.False(HasPreview(slots[last]));

                // The menu saves the choice before it tells the view, as MenuController does.
                Preferences.SetIntForKey(last, SelectedKey, false);
                CandySelectionView.SelectOmNomSlot(last);

                Assert.True(HasPreview(slots[last]));
                Assert.False(HasSpinner(slots[last]));
                Preferences.SetIntForKey(0, SelectedKey, false);
                CandySelectionView.SelectOmNomSlot(0);
            });
        }

        [Fact]
        public void ASavedDailySelectionIsBuiltWhenScrolledTo()
        {
            int last = OmNomSkinRegistry.TotalSkinCount - 1;
            WithOmNomPicker(selected: last, (window, slots) =>
            {
                window.SetScroll(new Vector(0f, window.GetMaxScroll().Y));
                Tick(60);

                Assert.True(HasPreview(slots[last]));
            });
        }

        [Fact]
        public void ThePressedFaceIsBuiltByTheFirstPress()
        {
            WithOmNomPicker(selected: 0, (window, slots) =>
            {
                Tick(60);
                Button slot = Assert.IsType<Button>(slots[1], exactMatch: false);
                Assert.False(HasPreview(slot, down: true));

                slot.SetState(Button.BUTTON_STATE.BUTTON_DOWN);
                BaseElement pressed = PreviewOf(slot, down: true);
                Assert.NotNull(pressed);
                Assert.False(HasSpinner(slot, down: true));

                slot.SetState(Button.BUTTON_STATE.BUTTON_UP);
                slot.SetState(Button.BUTTON_STATE.BUTTON_DOWN);
                Assert.Same(pressed, PreviewOf(slot, down: true));
            });
        }

        [Fact]
        public void PressingAShellKeepsItsSpinner()
        {
            // The slot has no preview yet, so a press must not jump the build queue.
            WithOmNomPicker(selected: 0, (window, slots) =>
            {
                Tick(60);
                Button slot = Assert.IsType<Button>(slots[^1], exactMatch: false);
                slot.SetState(Button.BUTTON_STATE.BUTTON_DOWN);

                Assert.True(HasSpinner(slot, down: true));
                Assert.False(HasPreview(slot, down: true));
            });
        }

        [Fact]
        public void OnlyTheSelectedPreviewKeepsItsAnimations()
        {
            // Every other face is one frozen pose. Scrolling past every skin and pressing it must not pile up
            // animations nothing plays.
            WithOmNomPicker(selected: 2, (window, slots) =>
            {
                for (float y = 0f; y <= window.GetMaxScroll().Y; y += 100f)
                {
                    window.SetScroll(new Vector(0f, y));
                    Tick(4);
                }

                foreach (BaseElement slot in slots)
                {
                    Button button = Assert.IsType<Button>(slot, exactMatch: false);
                    button.SetState(Button.BUTTON_STATE.BUTTON_DOWN);
                    button.SetState(Button.BUTTON_STATE.BUTTON_UP);
                }

                // Slot 0 is the classic Om Nom, which has no Flash XML timelines to drop.
                for (int i = 1; i < slots.Count; i++)
                {
                    Assert.True(HasPreview(slots[i]) && HasPreview(slots[i], down: true), $"slot {i} is not built");
                    Assert.Equal(i == 2, TimelineCount(PreviewOf(slots[i], down: false)) > 0);
                    Assert.Equal(0, TimelineCount(PreviewOf(slots[i], down: true)));
                }
            });
        }

        [Fact]
        public void ChangingTheSelectionMovesTheAnimations()
        {
            WithOmNomPicker(selected: 1, (window, slots) =>
            {
                Tick(60);
                Preferences.SetIntForKey(2, SelectedKey, false);
                CandySelectionView.SelectOmNomSlot(2);

                Assert.Equal(0, TimelineCount(PreviewOf(slots[1], down: false)));
                Assert.True(TimelineCount(PreviewOf(slots[2], down: false)) > 0);
            });
        }

        private static int TimelineCount(BaseElement element)
        {
            FieldInfo timelines = typeof(BaseElement).GetField("timelines", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(timelines);
            return ((Dictionary<int, Timeline>)timelines.GetValue(element)).Count
                + element.GetChilds().Values.Sum(TimelineCount);
        }

        private static void Tick(int frames)
        {
            // Previews wait for the background XML preparse, which real frames give time to finish and
            // instant headless ticks do not.
            FieldInfo preparse = typeof(CandySelectionView).GetField(
                "omNomXmlPreparseTask", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(preparse);
            (preparse.GetValue(null) as Task)?.Wait();

            for (int i = 0; i < frames; i++)
            {
                CandySelectionView.Update(1f / 60f);
            }
        }

        private static BaseElement Face(BaseElement slot, bool down)
        {
            return slot.GetChild(down ? 1 : 0);
        }

        private static bool HasPreview(BaseElement slot)
        {
            return HasPreview(slot, down: false);
        }

        private static bool HasPreview(BaseElement slot, bool down)
        {
            return PreviewOf(slot, down) != null;
        }

        private static BaseElement PreviewOf(BaseElement slot, bool down)
        {
            return Face(slot, down).GetChilds().Values.FirstOrDefault(c => c is GameObject);
        }

        private static bool HasSpinner(BaseElement slot)
        {
            return HasSpinner(slot, down: false);
        }

        private static bool HasSpinner(BaseElement slot, bool down)
        {
            return Face(slot, down).GetChilds().Values.Any(c => c is Image and not GameObject);
        }

        private static void WithOmNomPicker(int selected, Action<ScrollableContainer, List<BaseElement>> body)
        {
            _ = HeadlessGame.Boot();
            int previous = Preferences.GetIntForKey(SelectedKey);
            Preferences.SetIntForKey(selected, SelectedKey, false);

            LayoutSurfaces.WithSurface(2560, 1440, () =>
            {
                MenuController controller = new(Application.SharedRootController());
                try
                {
                    controller.ShowView(MenuController.VIEW_CANDY_SELECT);
                    CandySelectionView.SwitchToOmNomMode();
                    ScrollableContainer window = FindScroller(controller.GetView(MenuController.VIEW_CANDY_SELECT));
                    Assert.NotNull(window);
                    window.SetScroll(new Vector(0f, 0f));

                    BaseElement grid = window.GetChild(0);
                    List<BaseElement> slots = [];
                    for (int r = 0; r < grid.ChildsCount(); r++)
                    {
                        BaseElement row = grid.GetChild(r);
                        for (int c = 0; c < row.ChildsCount(); c++)
                        {
                            slots.Add(row.GetChild(c));
                        }
                    }

                    Assert.Equal(OmNomSkinRegistry.TotalSkinCount, slots.Count);
                    body(window, slots);
                }
                finally
                {
                    CandySelectionView.SwitchToCandyMode();
                    controller.Dispose();
                    Preferences.SetIntForKey(previous, SelectedKey, false);
                }
            });
        }

        private static ScrollableContainer FindScroller(BaseElement element)
        {
            if (element is ScrollableContainer scroller)
            {
                return scroller;
            }

            foreach (BaseElement child in element.GetChilds().Values)
            {
                ScrollableContainer found = child == null ? null : FindScroller(child);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }
    }
}
