using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

using CutTheRopeDX.Framework.Core;
using CutTheRopeDX.Framework.Visual;
using CutTheRopeDX.GameMain;

using Xunit;

using static CutTheRopeDX.Tests.MenuTimeTravelTests;

namespace CutTheRopeDX.Tests
{
    /// <summary>
    /// Covers custom star counts with mock packs and mock saves.
    /// </summary>
    public sealed class ExpandedStarMockTests
    {
        private const int Level = 1;

        private static readonly string[] StarNames = ["star1", "star2", "star3"];

        private static PackDefinition MockPack(string fields = "", int slot = 0, int levels = 25)
        {
            using JsonDocument json = JsonDocument.Parse($$"""
                {"packName":"BOX1_LABEL", "levelCount":{{levels}}, "unlockStars":0,
                 "boxBackground":["bgr_01_p1"], "boxCover":["bgr_01_cover"],
                 "musicPack":["ctr_original"], "packSpritesheet":"1", "packQuadIndex":0,
                 "sittingPlatform":0 {{(fields.Length > 0 ? "," + fields : "")}}}
                """);
            return PackConfig.ParsePackDefinition(json.RootElement, "mock_packs.json", slot, false);
        }

        /// <summary>Swaps in mock packs and an empty save, and puts everything back afterwards.</summary>
        private static void WithMocks(Dictionary<int, PackDefinition> mocks, MenuStyle style, Action body)
        {
            _ = HeadlessGame.Boot();
            List<PackDefinition> packs = (List<PackDefinition>)PackConfig.Packs;
            PackDefinition[] originalPacks = [.. packs];
            MenuStyle originalStyle = MenuTheme.Current;
            RootController root = Application.SharedRootController();
            (int rootPack, int rootLevel) = (root.Pack, root.Level);
            List<(int Slot, int Pack, int Level, int Stars, int Score, UNLOCKEDSTATE Unlocked)> saved = [];
            foreach (int slot in new[] { 0, 1 })
            {
                for (int p = 0; p < Preferences.GetPacksCount(); p++)
                {
                    for (int l = 0; l < 25; l++)
                    {
                        saved.Add((slot, p, l, Preferences.GetEarnedStarsForPackLevel(slot, p, l), Preferences.GetScoreForPackLevel(slot, p, l), Preferences.GetUnlockedForPackLevel(slot, p, l)));
                        Preferences.SetEarnedStarsForPackLevel(slot, 0, p, l);
                    }
                }
            }
            try
            {
                foreach ((int index, PackDefinition mock) in mocks)
                {
                    packs[index] = mock;
                }
                MenuTheme.Current = style;
                body();
            }
            finally
            {
                for (int i = 0; i < originalPacks.Length; i++)
                {
                    packs[i] = originalPacks[i];
                }
                foreach ((int slot, int p, int l, int stars, int score, UNLOCKEDSTATE unlocked) in saved)
                {
                    Preferences.SetEarnedStarsForPackLevel(slot, stars, p, l);
                    Preferences.SetScoreForPackLevel(slot, score, p, l);
                    Preferences.SetUnlockedForPackLevel(slot, unlocked, p, l);
                }
                MenuTheme.Current = originalStyle;
                (root.Pack, root.Level) = (rootPack, rootLevel);
            }
        }

        private static void Win(int levelStars, int collected, Action<BoxOpenClose> check)
        {
            WithMocks(new() { [0] = MockPack($"\"level{Level + 1}Stars\":{levelStars}") }, MenuStyle.Classic, () =>
            {
                GameController controller = HeadlessGame.LoadLevelWithController(0, Level);
                try
                {
                    BoxOpenClose box = (BoxOpenClose)controller.GetView(0).GetChild(4);
                    controller.LevelWon(LevelResultCalculator.Calculate(20f, collected));
                    check(box);
                }
                finally
                {
                    controller.Dispose();
                }
            });
        }

        private static string ResultText(BoxOpenClose box, string name)
        {
            return ((Text)box.result.GetChildWithName(name)).GetString();
        }

        [Fact]
        public void LevelSelectCounterShowsTheOpenBoxOnly()
        {
            WithMocks(new() { [0] = MockPack(), [1] = MockPack() }, MenuStyle.Classic, () =>
            {
                // The menu opens on the first box, which holds 10 of the save's 85 stars.
                for (int l = 0; l < 5; l++)
                {
                    Preferences.SetEarnedStarsForPackLevel(0, 2, 0, l);
                }
                for (int l = 0; l < 25; l++)
                {
                    Preferences.SetEarnedStarsForPackLevel(0, 3, 1, l);
                }
                MenuController controller = new(Application.SharedRootController());
                try
                {
                    controller.PreLevelSelect();
                    View view = controller.GetView(MenuController.VIEW_LEVEL_SELECT);
                    BaseElement counter = Assert.Single(All<BaseElement>(view), e => e.Name == "starText");
                    Assert.Equal("10/75", Assert.Single(All<Text>(counter)).GetString());
                }
                finally
                {
                    controller.Dispose();
                }
            });
        }

        [Theory]
        [InlineData(3, 3, true)]
        [InlineData(3, 2, false)]
        [InlineData(10, 10, true)]
        [InlineData(10, 3, false)]
        [InlineData(2, 2, true)]
        public void ConfettiMarksAPerfectClear(int levelStars, int collected, bool confetti)
        {
            Win(levelStars, collected, box => Assert.Equal(confetti, box.shouldShowConfetti));
        }

        [Theory]
        [InlineData(10, 3)]
        [InlineData(5, 3)]
        [InlineData(4, 3)]
        public void AnIncompleteClearDoesNotShowThreeFilledStars(int levelStars, int collected)
        {
            Win(levelStars, collected, box =>
            {
                bool fullRow = StarNames
                    .Select(name => (Image)box.result.GetChildWithName(name))
                    .All(star => star.visible && star.quadToDraw == 13);
                Assert.False(fullRow, $"{collected}/{levelStars} is drawn as three filled stars out of three");
            });
        }

        // Saves can hold more stars than a level allows: older versions never capped them.
        [Theory]
        [InlineData(3)]
        [InlineData(8)]
        [InlineData(10)]
        public void AnOverCapSaveStillDrawsTheThreeStarBadge(int savedStars)
        {
            WithMocks(new() { [0] = MockPack() }, MenuStyle.Classic, () =>
            {
                Preferences.SetUnlockedForPackLevel(0, UNLOCKEDSTATE.UNLOCKED, 0, Level);
                Preferences.SetEarnedStarsForPackLevel(0, savedStars, 0, Level);
                MenuController controller = new(Application.SharedRootController());
                try
                {
                    BaseElement button = controller.CreateButtonForLevelPack(Level, 0);
                    Assert.Contains(All<Image>(button), image => image.quadToDraw == 5);
                }
                finally
                {
                    controller.Dispose();
                }
            });
        }

        [Fact]
        public void AnOverCapSaveDoesNotCountExtraTowardsUnlocks()
        {
            WithMocks(new() { [0] = MockPack() }, MenuStyle.Classic, () =>
            {
                Preferences.SetEarnedStarsForPackLevel(0, 40, 0, Level);
                Assert.Equal(3, Preferences.GetTotalEarnedStarsInBox(0));
            });
        }

        // A map can hold more stars than the level requires.
        [Theory]
        [InlineData(7, 7)]
        [InlineData(7, 8)]
        public void TheTimeTravelStarFillsAtOrAboveTheMaximum(int levelStars, int collected)
        {
            WithTimeTravel(1920, 1080, _ =>
            {
                using TimeTravelResultScreen screen = new(null);
                screen.Show(LevelResultCalculator.Calculate(20f, collected), false, levelStars, 5);
                for (int i = 0; i < 500; i++)
                {
                    screen.Update(0.016f);
                }
                Assert.True(Assert.Single(screen.Stars).Root.updateable, "the star never filled");
            });
        }

        [Theory]
        [InlineData(7, 7)]
        [InlineData(7, 8)]
        public void TheClassicResultNeverCountsPastTheMaximum(int levelStars, int collected)
        {
            Win(levelStars, collected, box => Assert.Equal("7/7", ResultText(box, "starText")));
        }

        [Theory]
        [InlineData(3, 0, "LEVEL_CLEARED1")]
        [InlineData(3, 1, "LEVEL_CLEARED2")]
        [InlineData(10, 3, "LEVEL_CLEARED2")]
        [InlineData(2, 0, "LEVEL_CLEARED1")]
        [InlineData(1, 0, "LEVEL_CLEARED1")]
        public void NoStarsGivesTheNoStarMessage(int levelStars, int collected, string expected)
        {
            Win(levelStars, collected, box => Assert.Equal(Application.GetString(expected), ResultText(box, "passText")));
        }

        // In slot 1 the first pack belongs to slot 0, so the total has to step over it.
        [Theory]
        [InlineData(0, 6)]
        [InlineData(1, 6)]
        public void TotalsIncludeEveryPackInTheSlot(int slot, int expected)
        {
            Dictionary<int, PackDefinition> mocks = [];
            _ = HeadlessGame.Boot();
            for (int p = 0; p < Preferences.GetPacksCount(); p++)
            {
                mocks[p] = MockPack(slot: slot == 1 && p == 0 ? 0 : slot);
            }
            WithMocks(mocks, MenuStyle.Classic, () =>
            {
                Preferences.SetEarnedStarsForPackLevel(slot, 3, 1, 0);
                Preferences.SetEarnedStarsForPackLevel(slot, 3, 2, 0);
                Assert.Equal(expected, Preferences.GetTotalEarnedStarsInBox(slot));
            });
        }

        [Theory]
        [InlineData(3, (int)MenuStyle.TimeTravel)]
        [InlineData(0, (int)MenuStyle.TimeTravel)]
        [InlineData(0, (int)MenuStyle.Classic)]
        [InlineData(-1, (int)MenuStyle.Classic)]
        public void ALevelWithNoStarsOpens(int levelStars, int style)
        {
            WithMocks(new() { [0] = MockPack($"\"level{Level + 1}Stars\":{levelStars}") }, (MenuStyle)style, () =>
            {
                Exception error = Record.Exception(() => HeadlessGame.LoadLevel(0, Level));
                Assert.Null(error);
            });
        }
    }
}
