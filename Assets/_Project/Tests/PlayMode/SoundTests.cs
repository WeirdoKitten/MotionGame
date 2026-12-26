using System;
using FamilyAdventure.Presentation;
using NUnit.Framework;
using UnityEngine;
namespace FamilyAdventure.PlayTests
{
    // The goal sounds are made in code: each is short, heard (not silent) and never clips.
    public sealed class SoundTests
    {
        [Test] public void EverySoundIsShortClearAndClean()
        {
            foreach (Sfx sound in Enum.GetValues(typeof(Sfx)))
            {
                var clip = MotionSfx.Clip(sound);
                Assert.That(clip, Is.Not.Null, sound.ToString());
                Assert.That(clip.length, Is.GreaterThan(.1f).And.LessThan(1.2f), sound + " is short");
                var data = new float[clip.samples]; clip.GetData(data, 0);
                float peak = 0; foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
                Assert.That(peak, Is.GreaterThan(.1f).And.LessThanOrEqualTo(.951f), sound + " is heard and does not clip");
                Assert.That(Mathf.Abs(data[data.Length - 1]), Is.LessThan(.02f), sound + " ends in silence (no click)");
            }
            // The music stays well under every goal sound (at least three times quieter at its loudest).
            var music = MotionMusic.Make(); float musicPeak = 0; foreach (var v in music) musicPeak = Mathf.Max(musicPeak, Mathf.Abs(v));
            Assert.That(music.Length / (float)MotionSfx.Rate, Is.GreaterThan(8), "a loop long enough not to repeat too often");
            foreach (var goal in new[] { Sfx.Catch, Sfx.LineDone, Sfx.Dodge, Sfx.Jump, Sfx.Pose, Sfx.Win })
            {
                var clip = MotionSfx.Clip(goal); var data = new float[clip.samples]; clip.GetData(data, 0);
                float peak = 0; foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
                Assert.That(peak * MotionSfx.Volume, Is.GreaterThan(3 * musicPeak * MotionSfx.MusicVolume), goal + " is heard over the music");
            }
            // Muted: asked for, not heard.
            bool was = MotionSfx.Muted; int before = MotionSfx.Played;
            MotionSfx.Muted = true; MotionSfx.Play(Sfx.Catch);
            Assert.That(MotionSfx.Played, Is.EqualTo(before + 1)); Assert.That(MotionSfx.Last, Is.EqualTo(Sfx.Catch));
            MotionSfx.Muted = was;
        }
    }
}
