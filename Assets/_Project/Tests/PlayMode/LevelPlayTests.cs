using System.Collections;
using System.IO;
using System.Linq;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
namespace FamilyAdventure.PlayTests
{
    // Petualangan Gerak: pattern blocks, the built-in levels, saving and unlocking, the editor screen, and a
    // level played from start to end with simulated moves.
    public sealed class LevelPlayTests
    {
        string folder, oldKey;
        GameObject events;
        MotionMissionMenu menu;
        [SetUp] public void UseTestFolder()
        {
            folder = Path.Combine(Application.temporaryCachePath, "level-test-" + System.Guid.NewGuid().ToString("N"));
            LevelLibrary.Folder = folder; KreasiLibrary.Folder = Path.Combine(folder, "senam");
            oldKey = LevelLibrary.ProgressKey; LevelLibrary.ProgressKey = "level-test-" + System.Guid.NewGuid().ToString("N") + "/";
        }
        [TearDown] public void RemoveTestFolder()
        {
            foreach (var level in LevelLibrary.Examples()) LevelLibrary.Forget(level);
            foreach (var level in LevelLibrary.Saved()) LevelLibrary.Forget(level);
            LevelLibrary.Folder = null; KreasiLibrary.Folder = null; LevelLibrary.ProgressKey = oldKey;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

        [Test] public void BlocksAndBuiltInLevelsGoFromEasyToHard()
        {
            Assert.That(LevelBlocks.All.Select(k => k.id).Distinct().Count(), Is.EqualTo(LevelBlocks.All.Count));
            foreach (var kind in LevelBlocks.All)
            {
                Assert.That(kind.game, Is.InRange(LevelGame.Star, LevelGame.JumpDuck), kind.id);
                Assert.That(kind.defaultCount, Is.InRange(LevelBlock.MinCount, LevelBlock.MaxCount), kind.id);
                Assert.That(kind.seconds[0], Is.GreaterThanOrEqualTo(kind.seconds[1]), kind.id + " easy is not faster than medium");
                Assert.That(kind.seconds[1], Is.GreaterThanOrEqualTo(kind.seconds[2]), kind.id + " medium is not faster than hard");
                Assert.That(MotionUiSprite(kind.background), Is.True, kind.id + " background exists");
            }
            // Every mechanic gets quicker from Easy to Hard.
            var rock = new RockMechanic();
            rock.Difficulty = Difficulty.Easy; float easy = rock.Travel; rock.Difficulty = Difficulty.Hard; float hard = rock.Travel;
            Assert.That(easy, Is.GreaterThan(hard));
            var jump = new JumpDuckMechanic();
            jump.Difficulty = Difficulty.Easy; easy = jump.Travel; jump.Difficulty = Difficulty.Hard; hard = jump.Travel;
            Assert.That(easy, Is.GreaterThan(hard));
            // Built-in levels use known blocks and get longer and harder.
            var examples = LevelLibrary.Examples();
            Assert.That(examples.Count, Is.GreaterThanOrEqualTo(4));
            float last = 0;
            foreach (var level in examples)
            {
                Assert.That(level.IsExample, Is.True);
                Assert.That(level.blocks.All(b => LevelBlocks.Find(b.kind) != null), Is.True, level.name);
                Assert.That(level.Estimate(), Is.GreaterThan(last * .8f), level.name + " is not much shorter than the one before");
                last = level.Estimate();
            }
            Assert.That(examples[0].blocks.All(b => b.difficulty == 0), Is.True, "the first level is all easy");
            Assert.That(LevelBlocks.All.All(k => examples.Any(l => l.blocks.Any(b => b.kind == k.id))), Is.True, "every block is played in some built-in level");
            // A level is never easier than the one before it.
            for (int i = 1; i < examples.Count; i++)
                Assert.That(examples[i].blocks.Max(b => b.difficulty), Is.GreaterThanOrEqualTo(examples[i - 1].blocks.Max(b => b.difficulty)), examples[i].name);
            Assert.That(examples[examples.Count - 1].blocks.All(b => b.difficulty == 2), Is.True, "the last level is all hard");
        }
        static bool MotionUiSprite(string name) => Resources.Load<Texture2D>("Motion/" + name) != null;

        [Test] public void LevelsAreSavedAndOpenOneAfterAnother()
        {
            var examples = LevelLibrary.Examples();
            Assert.That(LevelLibrary.Open(examples, 0), Is.True);
            Assert.That(LevelLibrary.Open(examples, 1), Is.False, "level 2 waits for level 1");
            LevelLibrary.Record(examples[0], 0);
            Assert.That(LevelLibrary.Best(examples[0]), Is.Zero, "finishing counts even with no stars");
            Assert.That(LevelLibrary.Open(examples, 1), Is.True);
            LevelLibrary.Record(examples[0], 7); LevelLibrary.Record(examples[0], 3);
            Assert.That(LevelLibrary.Best(examples[0]), Is.EqualTo(7), "the best score stays");

            var mine = new MotionLevel { name = "Level Uji" }; mine.blocks.Add(new LevelBlock("lompat", 2, 9));
            Assert.That(LevelLibrary.Save(mine), Is.True); Assert.That(mine.id, Is.Not.Empty);
            var saved = LevelLibrary.Saved().Single();
            Assert.That(saved.name, Is.EqualTo("Level Uji")); Assert.That(saved.blocks[0].kind, Is.EqualTo("lompat"));
            Assert.That(saved.blocks[0].difficulty, Is.EqualTo(2)); Assert.That(saved.blocks[0].count, Is.EqualTo(9));
            LevelLibrary.Delete(saved); Assert.That(LevelLibrary.Saved(), Is.Empty);

            // A changed built-in level takes the original's place (same number, same progress) until it is restored.
            var original = examples[2];
            var changed = original.Copy(); changed.name = "Lompat Kelas A"; changed.blocks.RemoveAt(0); changed.blocks[0].count = 3;
            Assert.That(LevelLibrary.Save(changed), Is.True); Assert.That(changed.id, Is.EqualTo(original.id));
            Assert.That(LevelLibrary.Saved(), Is.Empty, "not listed with the levels made here");
            var now = LevelLibrary.Examples();
            Assert.That(now.Count, Is.EqualTo(examples.Count)); Assert.That(now[2].id, Is.EqualTo(original.id));
            Assert.That(now[2].name, Is.EqualTo("Lompat Kelas A")); Assert.That(now[2].blocks.Count, Is.EqualTo(original.blocks.Count - 1));
            Assert.That(LevelLibrary.IsChanged(now[2]), Is.True); Assert.That(LevelLibrary.IsChanged(now[1]), Is.False);
            Assert.That(LevelLibrary.Best(now[0]), Is.EqualTo(7), "progress is kept");
            LevelLibrary.Restore(now[2]);
            Assert.That(LevelLibrary.Examples()[2].name, Is.EqualTo(original.name)); Assert.That(LevelLibrary.IsChanged(LevelLibrary.Examples()[2]), Is.False);
            Assert.That(LevelLibrary.Defaults()[2].blocks.Count, Is.EqualTo(original.blocks.Count), "the original is never changed");
        }

        static IEnumerator Calibrate(MotionGame game)
        {
            game.Sensor.UsePointer = false;
            game.Sensor.Inject(MotionGame.BodyZone.center, 1, .08f); yield return null;
            for (float t = 0; t < 12 && game.State != MotionGame.Phase.Play; t += Time.unscaledDeltaTime) yield return null;
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Play));
        }

        // The editor screen: build a level from blocks, change it, save it; then play a short level to the end,
        // catching every star and jumping every log, and see it recorded on the map.
        [UnityTest] public IEnumerator LevelMadeOnTheEditorIsPlayedToTheEnd()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            menu = MotionMissionMenu.Open(null); yield return null;
            menu.OpenLevelEditor(); var studio = menu.Adventure;
            Assert.That(studio, Is.Not.Null);
            yield return null; yield return MotionGamesPlayTests.Shot("level-map.png");
            Assert.That(studio.Examples.Count, Is.EqualTo(LevelLibrary.Examples().Count)); Assert.That(studio.Listed, Is.Empty);

            studio.Edit(new MotionLevel { name = "Level Uji" }); yield return null;
            Assert.That(studio.Editing, Is.Not.Null); Assert.That(studio.Selected, Is.EqualTo(-1));
            studio.AddBlock("bintang-tangan"); studio.AddBlock("batu"); studio.AddBlock("lompat");
            Assert.That(studio.Editing.blocks.Select(b => b.kind), Is.EqualTo(new[] { "bintang-tangan", "batu", "lompat" }));
            Assert.That(studio.Editing.blocks.All(b => b.difficulty == 1), Is.True, "new blocks start at Sedang");
            Assert.That(studio.Selected, Is.EqualTo(2)); Assert.That(studio.Dirty, Is.True);
            studio.SetDifficulty(2); Assert.That(studio.Editing.blocks[2].difficulty, Is.EqualTo(2));
            studio.AddBlock("merunduk"); Assert.That(studio.Editing.blocks[3].difficulty, Is.EqualTo(2), "a new block takes the chosen block's difficulty");
            studio.ChangeCount(-100); Assert.That(studio.Editing.blocks[3].count, Is.EqualTo(LevelBlock.MinCount));
            studio.ChangeCount(100); Assert.That(studio.Editing.blocks[3].count, Is.EqualTo(LevelBlock.MaxCount));
            studio.MoveSelected(-1); Assert.That(studio.Editing.blocks[2].kind, Is.EqualTo("merunduk")); Assert.That(studio.Selected, Is.EqualTo(2));
            studio.DuplicateSelected(); Assert.That(studio.Editing.blocks.Count, Is.EqualTo(5)); Assert.That(studio.Selected, Is.EqualTo(3));
            studio.RemoveSelected(); Assert.That(studio.Editing.blocks.Count, Is.EqualTo(4));
            yield return null; yield return MotionGamesPlayTests.Shot("level-editor.png");
            Assert.That(studio.Save(), Is.True); Assert.That(studio.Dirty, Is.False);
            studio.ShowMap(); yield return null;
            Assert.That(studio.Listed.Single().name, Is.EqualTo("Level Uji"));
            // Any number of levels can be made; their own screen lists them all.
            studio.Edit(new MotionLevel { name = "Level Dua" }); studio.AddBlock("lompat"); Assert.That(studio.Save(), Is.True);
            studio.Edit(new MotionLevel { name = "Level Tiga" }); studio.AddBlock("batu"); Assert.That(studio.Save(), Is.True);
            studio.ShowMine(); yield return null;
            Assert.That(studio.Listed.Select(l => l.name), Is.EquivalentTo(new[] { "Level Uji", "Level Dua", "Level Tiga" }));
            Assert.That(studio.GetComponentsInChildren<RectTransform>().Count(r => r.name.StartsWith("Level ") && r.parent != null && r.parent.name == "Content"), Is.EqualTo(3));
            yield return MotionGamesPlayTests.Shot("level-mine.png");
            studio.ShowMap(); yield return null;

            // A built-in level, even a locked one, opens its panel and can be changed in place, then restored.
            studio.ShowLevel(3); yield return null; Assert.That(studio.Shown, Is.Not.Null);
            yield return MotionGamesPlayTests.Shot("level-panel.png");
            studio.HideLevel(); Assert.That(studio.Shown, Is.Null);
            studio.Edit(studio.Examples[3].Copy()); yield return null;
            studio.Select(0); studio.SetDifficulty(1); studio.RemoveSelected();
            Assert.That(studio.Save(), Is.True); Assert.That(studio.Status, Is.EqualTo("Level bawaan diubah"));
            studio.ShowMap(); yield return null;
            Assert.That(studio.Listed.Count, Is.EqualTo(3), "a changed built-in level is not a new level");
            Assert.That(LevelLibrary.IsChanged(studio.Examples[3]), Is.True);
            Assert.That(studio.Examples[3].blocks.Count, Is.EqualTo(LevelLibrary.Defaults()[3].blocks.Count - 1));
            studio.RestoreExample(studio.Examples[3]); studio.ShowMap(); yield return null;
            Assert.That(LevelLibrary.IsChanged(studio.Examples[3]), Is.False);

            // A short level: three stars for the hands, then three logs to jump, both easy.
            var level = new MotionLevel { name = "Pendek" };
            level.blocks.Add(new LevelBlock("bintang-tangan", 0, 3)); level.blocks.Add(new LevelBlock("lompat", 0, 3));
            Assert.That(LevelLibrary.Save(level), Is.True);
            studio.Play(level);
            var game = studio.Current; Assert.That(game, Is.Not.Null);
            yield return Calibrate(game);
            bool shot = false, sawIntro = false, sawStar = false, sawJump = false; int acted = -1;
            for (float t = 0; t < 60 && game.State == MotionGame.Phase.Play; t += Time.unscaledDeltaTime)
            {
                if (game.Introducing) sawIntro = true;
                if (!game.Introducing && game.Current is StarMechanic star && star.Star != null)
                {
                    sawStar = true; game.Sensor.Inject(star.StarPoint);
                    if (!shot) { shot = true; yield return MotionGamesPlayTests.Shot("level-play.png"); }
                }
                if (!game.Introducing && game.Current is JumpDuckMechanic jump && jump.NextObstacle == 0 && jump.NextArrival < .2f && acted != jump.Sent * 10 + jump.Points)
                {
                    sawJump = true; acted = jump.Sent * 10 + jump.Points; jump.SimulateJump();
                }
                yield return null;
            }
            Assert.That(sawIntro, Is.True, "each block is introduced"); Assert.That(sawStar, Is.True); Assert.That(sawJump, Is.True);
            Assert.That(game.State, Is.EqualTo(MotionGame.Phase.Done)); Assert.That(game.Complete, Is.True);
            Assert.That(game.Results.Select(r => r.kind), Is.EqualTo(new[] { "bintang-tangan", "lompat" }));
            Assert.That(game.Results[0].points, Is.EqualTo(3)); Assert.That(game.Results[1].points, Is.EqualTo(3));
            Assert.That(game.Score, Is.EqualTo(6));
            Assert.That(LevelLibrary.Best(level), Is.EqualTo(6), "the finished level is recorded");
            yield return MotionGamesPlayTests.Shot("level-result.png");
            game.Quit(); yield return null;
            Assert.That(studio.Current, Is.Null);
            Assert.That(studio.Listed.Any(l => l.name == "Pendek"), Is.True, "the map is shown again");
            studio.Close(); yield return null;
            Assert.That(menu.Adventure, Is.Null);
        }

        // The three doors keep playing and editing apart: Petualangan Gerak only plays (the map and "Dari Guru",
        // with what the teacher made), and the editing tools are behind Game Editor.
        [UnityTest] public IEnumerator PetualanganGerakOnlyPlaysAndGameEditorHoldsTheTools()
        {
            LogAssert.ignoreFailingMessages = true; MotionSensor.AllowCamera = false;
            events = new GameObject("Events", typeof(EventSystem));
            var made = new MotionLevel { name = "Dari Bu Guru" }; made.blocks.Add(new LevelBlock("bintang-tangan", 0, 3));
            Assert.That(LevelLibrary.Save(made), Is.True);
            var senam = new KreasiRoutine { name = "Senam Guru" }; senam.blocks.Add(new KreasiBlock(KreasiMoves.All[0].id, 2));
            Assert.That(KreasiLibrary.Save(senam), Is.True);
            menu = MotionMissionMenu.Open(null); yield return null;
            Assert.That(menu.Shown, Is.EqualTo(MotionMissionMenu.Page.Home));

            string[] Words(Component c) => c.GetComponentsInChildren<UnityEngine.UI.Text>().Select(t => t.text).ToArray();
            string[] editing = { "Ubah", "Hapus", "Buat level baru", "Rekam gerakan", "Kembalikan ke bawaan" };

            // Petualangan Gerak: the map plays and leads to "Dari Guru"; nothing on it changes a level.
            menu.OpenAdventure(); var studio = menu.Adventure; yield return null;
            Assert.That(studio.EditorMode, Is.False);
            Assert.That(Words(studio).Intersect(editing), Is.Empty, "no editing on the map");
            Assert.That(Words(studio).Any(w => w.StartsWith("Level buatanku")), Is.False);
            studio.ShowLevel(0); yield return null;
            Assert.That(Words(studio.Shown), Does.Contain("Mainkan")); Assert.That(Words(studio.Shown).Intersect(editing), Is.Empty);
            studio.HideLevel();
            studio.ShowTeacher(); yield return null; yield return MotionGamesPlayTests.Shot("dari-guru.png");
            Assert.That(studio.Listed.Select(l => l.name), Is.EqualTo(new[] { "Dari Bu Guru" }));
            Assert.That(studio.Senam.Any(r => r.name == "Senam Guru"), Is.True);
            Assert.That(Words(studio).Intersect(editing), Is.Empty, "Dari Guru only plays");
            // A senam from the teacher plays from here, and "Dari Guru" comes back after it.
            studio.PlaySenam(studio.Senam.First(r => r.name == "Senam Guru")); yield return null;
            Assert.That(studio.SenamGame, Is.Not.Null);
            studio.SenamGame.Quit(); yield return null;
            Assert.That(studio.SenamGame, Is.Null); Assert.That(Words(studio), Does.Contain(LevelStudio.TeacherTitle));
            studio.Close(); yield return null;
            Assert.That(menu.Adventure, Is.Null); Assert.That(menu.Shown, Is.EqualTo(MotionMissionMenu.Page.Home));

            // Game Editor: Senam Kreasi, the level editor and Rekam Gerakan.
            menu.ShowTools(); yield return null;
            Assert.That(menu.GetComponentsInChildren<UnityEngine.UI.Button>().Count(b => b.name.StartsWith("Tool ")), Is.EqualTo(3));
            menu.OpenLevelEditor(); yield return null;
            Assert.That(menu.Adventure.EditorMode, Is.True); Assert.That(Words(menu.Adventure), Does.Contain("Buat level baru"));
            menu.Adventure.Close(); yield return null;
            Assert.That(menu.Shown, Is.EqualTo(MotionMissionMenu.Page.Tools), "back on the Game Editor page");
            menu.OpenRecordings(); yield return null;
            Assert.That(menu.Adventure.Recordings, Is.Not.Null, "Rekam Gerakan opens on the recordings");
            menu.Adventure.Close(); yield return null;
            menu.OpenKreasi(); yield return null;
            Assert.That(menu.Studio, Is.Not.Null);
            menu.Studio.Close(); yield return null;
        }

        [UnityTearDown] public IEnumerator Clean()
        {
            MotionSensor.AllowCamera = true;
            if (menu != null) Object.Destroy(menu.gameObject);
            if (events != null) Object.Destroy(events);
            yield return null;
        }
    }
}
