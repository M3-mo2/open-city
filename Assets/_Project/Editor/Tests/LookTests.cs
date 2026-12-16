using NUnit.Framework;
using OpenCity.World;
using UnityEngine;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the atmosphere ramp: the hour decides the haze, the sky and how bright the sun disk is, and it does so as a
    /// pure function so a look change is a test result instead of a screenshot review. The blend itself is only
    /// reachable through <see cref="AtmosphereRamp.Evaluate"/>, which is what the controller calls every frame.
    /// </summary>
    public class AtmosphereRampTests
    {
        AtmospherePalette m_Palette;

        [SetUp]
        public void SetUp() => m_Palette = new AtmospherePalette();

        [Test]
        public void SunAtItsHighestIsClearAndUsesTheDayPalette()
        {
            AtmosphereSample noon = AtmosphereRamp.Evaluate(90f, 1f, m_Palette);

            Assert.AreEqual(0f, noon.Night, 0.0001f, "the sun at 90 degrees is not night");
            Assert.AreEqual(0f, noon.Dusk, 0.0001f, "the sun at 90 degrees is not dusk");
            Assert.AreEqual(m_Palette.dayFog.r, noon.FogColour.r, 0.0001f);
            Assert.AreEqual(m_Palette.dayDensity, noon.FogDensity, 0.0000001f);
            Assert.Greater(noon.SunAmount, 0.9f);
        }

        [Test]
        public void SunWellBelowTheHorizonIsNightWithTheNightPalette()
        {
            AtmosphereSample night = AtmosphereRamp.Evaluate(-40f, 0f, m_Palette);

            Assert.AreEqual(1f, night.Night, 0.0001f);
            Assert.AreEqual(m_Palette.nightFog.b, night.FogColour.b, 0.0001f);
            Assert.AreEqual(m_Palette.nightDensity, night.FogDensity, 0.0000001f);
            Assert.AreEqual(0f, night.SunAmount, 0.0001f);
        }

        [Test]
        public void DuskIsHazierThanNoonAndWarmerThanDay()
        {
            // The control: without a dusk key the haze would never thicken, so this asserts both the ramp and its
            // direction. Sunset is when the air reads as air.
            AtmosphereSample noon = AtmosphereRamp.Evaluate(60f, 1f, m_Palette);
            AtmosphereSample dusk = AtmosphereRamp.Evaluate(0f, 0.45f, m_Palette);

            Assert.Greater(dusk.FogDensity, noon.FogDensity, "dusk haze must be thicker than midday haze");
            Assert.Greater(dusk.Dusk, 0.9f, "the sun on the horizon is the dusk key");
            Assert.Greater(dusk.FogColour.r, noon.FogColour.r, "dusk haze must be warmer than daytime haze");
        }

        [Test]
        public void NightFactorRisesAsTheSunGoesDown()
        {
            float previous = -1f;
            for (float elevation = 10f; elevation >= -20f; elevation -= 5f)
            {
                float night = AtmosphereRamp.NightFactor(elevation);
                Assert.GreaterOrEqual(night, previous, "night must never fall as the sun sets (elevation " + elevation + ")");
                previous = night;
            }

            Assert.AreEqual(1f, AtmosphereRamp.NightFactor(-90f), 0.0001f);
            Assert.AreEqual(0f, AtmosphereRamp.NightFactor(45f), 0.0001f);
        }

        [Test]
        public void DensityNeverExceedsThePaletteCeiling()
        {
            // A typo in a palette field must not turn the whole frame into fog soup.
            m_Palette.duskDensity = 5f;
            m_Palette.maxDensity = 0.02f;

            AtmosphereSample sample = AtmosphereRamp.Evaluate(0f, 0.4f, m_Palette);

            Assert.LessOrEqual(sample.FogDensity, 0.02f);
            Assert.Greater(sample.FogDensity, 0f);
        }

        [Test]
        public void SunGradeIsIdentityAtNoonAndLeavesTheLightAlone()
        {
            var tint = new Color(1f, 0.62f, 0.34f);
            SunGrade noon = AtmosphereRamp.GradeSun(Color.white, 1f, tint, 0f, 0.25f, 0.06f);

            Assert.AreEqual(1f, noon.Colour.r, 0.0001f);
            Assert.AreEqual(1f, noon.Colour.g, 0.0001f, "no dusk means no warmth shift");
            Assert.AreEqual(1f, noon.Intensity, 0.0001f, "the grade never dims a light the day cycle already lit");
        }

        [Test]
        public void DuskWarmsTheSunWithoutOvershootingAndNightKeepsTheFloor()
        {
            var tint = new Color(1f, 0.62f, 0.34f);
            SunGrade dusk = AtmosphereRamp.GradeSun(new Color(1f, 0.97f, 0.92f), 0.6f, tint, 1f, 0.5f, 0.06f);

            // Control: with warmth at zero the same input must stay untouched.
            SunGrade plain = AtmosphereRamp.GradeSun(new Color(1f, 0.97f, 0.92f), 0.6f, tint, 1f, 0f, 0.06f);
            Assert.AreEqual(0.97f, plain.Colour.g, 0.0001f);

            Assert.Less(dusk.Colour.g, 0.97f, "the low sun is pulled towards the dusk tint");
            Assert.Greater(dusk.Colour.g, 0.62f, "half warmth must not overshoot the tint");
            Assert.AreEqual(0.6f, dusk.Intensity, 0.0001f);

            SunGrade night = AtmosphereRamp.GradeSun(Color.white, 0.02f, tint, 0f, 0.25f, 0.06f);
            Assert.AreEqual(0.06f, night.Intensity, 0.0001f, "night keeps a directional term");
        }

        [Test]
        public void HeightFalloffAndBaseHeightReachTheSample()
        {
            m_Palette.heightFalloff = 0.08f;
            m_Palette.baseHeight = 2f;

            AtmosphereSample sample = AtmosphereRamp.Evaluate(20f, 1f, m_Palette);

            Assert.AreEqual(0.08f, sample.FogHeightFalloff, 0.00001f);
            Assert.AreEqual(2f, sample.FogBaseHeight, 0.00001f, "the shader needs the same base height the palette names");
        }
    }

    /// <summary>
    /// Pins the street grid the asphalt shader paints from: lane markings sit on multiples of cellSize/blocksPerAxis,
    /// which is exactly where <see cref="ProceduralCity"/> puts its road bands.
    /// </summary>
    public class CityLookGridTests
    {
        [Test]
        public void GridPeriodIsCellSizePerBlockAxis()
        {
            Vector4 grid = CityLook.RoadGrid(256f, 2, 14f);

            Assert.AreEqual(128f, grid.x, 0.001f, "two blocks per axis puts a road every 128 m");
            Assert.AreEqual(7f, grid.y, 0.001f, "a 14 m road is 7 m either side of its centre line");
            Assert.AreEqual(CityLook.DefaultDashLength, grid.z, 0.001f);
            Assert.AreEqual(CityLook.DefaultEdgeInset, grid.w, 0.001f);
        }

        [Test]
        public void FourBlocksPerAxisHalveThePeriod()
        {
            Assert.AreEqual(64f, CityLook.RoadGrid(256f, 4, 12f).x, 0.001f);
        }

        [Test]
        public void DegenerateInputsStillProduceAPaintableGrid()
        {
            // A zero cell size or width would divide by zero in the shader's frac(); the publisher must never send one.
            Vector4 grid = CityLook.RoadGrid(0f, 0, 0f, 0f, -5f);

            Assert.Greater(grid.x, 0f);
            Assert.Greater(grid.y, 0f);
            Assert.Greater(grid.z, 0f);
            Assert.AreEqual(0f, grid.w, 0.0001f, "a negative inset is clamped, not passed through");
        }
    }
}
