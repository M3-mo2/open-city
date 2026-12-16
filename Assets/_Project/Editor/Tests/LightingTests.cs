using System;
using NUnit.Framework;
using OpenCity.Core;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the measured visual defect "the city reads as a dim, flat street at 0.38 even though it is mid-morning".
    /// These are assertions on the real day-cycle and atmosphere ramps — the same values the renderer receives — so a
    /// later edit that darkens the morning again fails here instead of in a screenshot review.
    /// </summary>
    public class DayCycleBrightnessTests
    {
        static float Luminance(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        /// <summary>How much light the scene receives: sun radiance plus sky ambient, both intensity-weighted.</summary>
        static float Illumination(DaySample sample) =>
            Luminance(sample.SunColour) * sample.SunIntensity + Luminance(sample.AmbientColour) * sample.AmbientIntensity;

        [Test]
        public void MidMorningSunIsHighAndBright()
        {
            var cycle = new DayCycle(new TimeOfDaySettings());
            DaySample morning = cycle.Evaluate(new WorldClock().StartTime);

            Assert.AreEqual(WorldClock.MidMorning, new WorldClock().StartTime, 0.0001f, "the session start hour this test pins");
            Assert.Greater(morning.SunElevationDegrees, 60f, "0.38 must be a high morning sun, not a dawn sliver");
            Assert.Less(morning.SunElevationDegrees, 75f, "and still clearly morning, not noon overhead");
            Assert.GreaterOrEqual(morning.SunIntensity, 1.8f,
                "the directional light at the start hour must be at full strength, was " + morning.SunIntensity);
            Assert.GreaterOrEqual(Illumination(morning), 2f,
                "sun + ambient at 0.38 must reach the 'clearly lit' budget, was " + Illumination(morning));
        }

        [Test]
        public void MidMorningIsNeutralWhiteNotAmber()
        {
            DaySample morning = new DayCycle(new TimeOfDaySettings()).Evaluate(0.38f);

            Assert.GreaterOrEqual(morning.SunColour.r, 0.9f, "a 65-degree sun is white, not orange");
            Assert.GreaterOrEqual(morning.SunColour.g, 0.9f, "the old ramp handed 0.38 the amber sunrise tint");
            Assert.GreaterOrEqual(morning.SunColour.b, 0.8f);
            Assert.GreaterOrEqual(morning.SunColour.r, morning.SunColour.b, "the key stays faintly warm, never blue");
        }

        [Test]
        public void NightAtZeroKeepsItsOldLook()
        {
            DaySample night = new DayCycle(new TimeOfDaySettings()).Evaluate(0f);

            Assert.Less(night.SunIntensity, 0.05f, "midnight must not gain daylight because the morning was raised");
            Assert.Less(night.AmbientIntensity, 0.15f, "the ambient peak was raised, so the night key was lowered back");
            Assert.Greater(night.SunColour.b, night.SunColour.r, "the night key is blue, unchanged");
            Assert.Less(Illumination(night), 0.25f, "night is still night");
            Assert.Greater(Illumination(new DayCycle(new TimeOfDaySettings()).Evaluate(0.38f)), Illumination(night) * 20f,
                "the morning/night contrast is what makes the daylight read as daylight");
        }

        [Test]
        public void MorningCarriesNearlyAsMuchLightAsNoon()
        {
            var cycle = new DayCycle(new TimeOfDaySettings());
            float morning = Illumination(cycle.Evaluate(0.38f));
            float noon = Illumination(cycle.Evaluate(0.5f));

            Assert.Greater(morning, noon * 0.9f, "the 0.30-0.50 shoulder must not leave the start hour in shadow");
            Assert.LessOrEqual(morning, noon * 1.05f, "and the morning must not out-light noon");
        }

        [Test]
        public void DayFogLetsTwoBlocksThrough()
        {
            var palette = new AtmospherePalette();
            AtmosphereSample day = AtmosphereRamp.Evaluate(65f, 1f, palette);
            AtmosphereSample night = AtmosphereRamp.Evaluate(-20f, 0f, palette);

            // Two blocks = 2 x 128 m at the default two-blocks-per-axis layout.
            float transmission = (float)Math.Exp(-day.FogDensity * 256f);
            Assert.GreaterOrEqual(transmission, 0.7f,
                "two blocks must stay legible, transmission " + transmission + " at " + day.FogDensity + "/m");
            Assert.LessOrEqual(day.FogDensity, 0.0016f);
            Assert.AreEqual(palette.nightDensity, night.FogDensity, 0.0000001f, "the night haze is untouched");
        }

        [Test]
        public void TheSkyIsBrightEnoughToJustifyTheAmbient()
        {
            AtmosphereSample day = AtmosphereRamp.Evaluate(65f, 1f, new AtmospherePalette());

            Assert.Greater(Luminance(day.HorizonColour), 0.7f, "a mid-morning horizon reads as bright overcast at worst");
            Assert.Greater(Luminance(day.ZenithColour), 0.25f, "the zenith must not stay navy at 10 a.m.");
            Assert.AreEqual(0f, day.Night, 0.0001f);
        }
    }
}
