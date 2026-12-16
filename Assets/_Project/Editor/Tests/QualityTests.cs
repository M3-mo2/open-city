using System.Collections.Generic;
using NUnit.Framework;
using OpenCity.Core;
using OpenCity.World;

namespace OpenCity.Editor.Tests
{
    /// <summary>
    /// Pins the tier resolution rules: the URL query wins, is remembered, case does not matter, an unknown value falls
    /// back to Medium without erasing the stored choice, and absence walks store then default. The parser is pure C#,
    /// so these run without a browser or a PlayerPrefs.
    /// </summary>
    public class QualityQueryTests
    {
        sealed class MemoryStore : IQualityStore
        {
            readonly Dictionary<string, string> m_Values = new Dictionary<string, string>();

            public int Writes;

            public bool TryGet(string key, out string value) => m_Values.TryGetValue(key, out value);

            public void Set(string key, string value)
            {
                m_Values[key] = value;
                Writes++;
            }
        }

        [Test]
        public void ParsesEveryTierInAnyCaseAndWithWhitespace()
        {
            Assert.AreEqual(QualityTier.Low, QualityPreference.ParseOrDefault("low"));
            Assert.AreEqual(QualityTier.Low, QualityPreference.ParseOrDefault("LOW"));
            Assert.AreEqual(QualityTier.Medium, QualityPreference.ParseOrDefault(" Medium "));
            Assert.AreEqual(QualityTier.High, QualityPreference.ParseOrDefault("hIgH"));
        }

        [Test]
        public void UnknownEmptyAndNullValuesFallBackToMedium()
        {
            Assert.AreEqual(QualityTier.Medium, QualityPreference.ParseOrDefault("ultra"));
            Assert.AreEqual(QualityTier.Medium, QualityPreference.ParseOrDefault(""));
            Assert.AreEqual(QualityTier.Medium, QualityPreference.ParseOrDefault(null));
            Assert.AreEqual(QualityTier.Medium, QualityPreference.ParseOrDefault("1"));
            Assert.IsFalse(QualityPreference.TryParse("ultra", out QualityTier _));
        }

        [Test]
        public void ReadsTheTierFromAFullBareOrHashQuery()
        {
            Assert.IsTrue(QualityPreference.TryReadQuery("https://webgl.example.app/?q=low", out string full));
            Assert.AreEqual("low", full);

            Assert.IsTrue(QualityPreference.TryReadQuery("?q=high", out string bare));
            Assert.AreEqual("high", bare);

            Assert.IsTrue(QualityPreference.TryReadQuery("https://webgl.example.app/#q=medium", out string hash));
            Assert.AreEqual("medium", hash);

            Assert.IsTrue(QualityPreference.TryReadQuery("https://x/?q=low#fragment", out string withFragment));
            Assert.AreEqual("low", withFragment);
        }

        [Test]
        public void ReadsTheTierInsideALongerQueryAndMatchesTheKeyCaseInsensitively()
        {
            Assert.IsTrue(QualityPreference.TryReadQuery("https://x/?seed=1337&Q=High&debug=1", out string value));
            Assert.AreEqual("High", value);
        }

        [Test]
        public void IgnoresOtherParametersAndMissingValues()
        {
            Assert.IsFalse(QualityPreference.TryReadQuery("https://x/?quality=low", out string _));
            Assert.IsFalse(QualityPreference.TryReadQuery("https://x/", out string _));
            Assert.IsFalse(QualityPreference.TryReadQuery("https://x/?q", out string _));
            Assert.IsFalse(QualityPreference.TryReadQuery(null, out string _));

            // The key matches, but the value is not a tier: reading the raw value must not imply it parsed.
            Assert.IsTrue(QualityPreference.TryReadQuery("https://x/?q=lowish", out string lowish));
            Assert.AreEqual("lowish", lowish);
            Assert.IsFalse(QualityPreference.TryParse(lowish, out QualityTier _));
        }

        [Test]
        public void EmptyQueryValueIsTreatedAsUnknownAndNotAsAChoice()
        {
            Assert.IsTrue(QualityPreference.TryReadQuery("https://x/?q=", out string value));
            Assert.AreEqual("", value);
            Assert.AreEqual(QualityTier.Medium, QualityPreference.Resolve("https://x/?q=", null, out QualitySource source));
            Assert.AreEqual(QualitySource.Query, source);
        }

        [Test]
        public void StoredTierIsUsedWhenTheUrlSaysNothing()
        {
            var store = new MemoryStore();
            store.Set(QualityPreference.PrefsKey, "high");

            Assert.AreEqual(QualityTier.High, QualityPreference.Resolve("https://x/", store, out QualitySource source));
            Assert.AreEqual(QualitySource.PlayerPrefs, source);
        }

        [Test]
        public void NothingAnywhereMeansMediumByDefault()
        {
            var store = new MemoryStore();

            Assert.AreEqual(QualityTier.Medium, QualityPreference.Resolve("https://x/", store, out QualitySource source));
            Assert.AreEqual(QualitySource.Default, source);
            Assert.AreEqual(QualityTier.Medium, QualityPreference.DefaultTier);
        }

        [Test]
        public void QueryWinsAndIsRememberedForTheNextLoad()
        {
            var store = new MemoryStore();
            store.Set(QualityPreference.PrefsKey, "high");

            Assert.AreEqual(QualityTier.Low, QualityPreference.Resolve("https://x/?q=low", store, out QualitySource source));
            Assert.AreEqual(QualitySource.Query, source);
            Assert.IsTrue(store.TryGet(QualityPreference.PrefsKey, out string stored));
            Assert.AreEqual("low", stored, "the query value must be stored lower-case so the parser reads it back");

            // Next load carries no query: the URL choice survives.
            Assert.AreEqual(QualityTier.Low, QualityPreference.Resolve("https://x/", store, out QualitySource next));
            Assert.AreEqual(QualitySource.PlayerPrefs, next);
        }

        [Test]
        public void UnknownQueryDoesNotEraseTheStoredChoice()
        {
            var store = new MemoryStore();
            store.Set(QualityPreference.PrefsKey, "high");

            Assert.AreEqual(QualityTier.Medium, QualityPreference.Resolve("https://x/?q=ultra", store, out QualitySource source));
            Assert.AreEqual(QualitySource.Query, source);

            Assert.IsTrue(store.TryGet(QualityPreference.PrefsKey, out string stored));
            Assert.AreEqual("high", stored, "a typo in a link must not overwrite the player's saved tier");
        }

        [Test]
        public void LabelsAndStoredValuesRoundTrip()
        {
            Assert.AreEqual("Low", QualityPreference.Label(QualityTier.Low));
            Assert.AreEqual("Medium", QualityPreference.Label(QualityTier.Medium));
            Assert.AreEqual("High", QualityPreference.Label(QualityTier.High));

            foreach (QualityTier tier in new[] { QualityTier.Low, QualityTier.Medium, QualityTier.High })
            {
                Assert.IsTrue(QualityPreference.TryParse(QualityPreference.StoredValue(tier), out QualityTier parsed));
                Assert.AreEqual(tier, parsed);
            }
        }
    }

    /// <summary>
    /// Pins the budget table itself: every row must be a ladder, and Low must be the column that keeps a software
    /// renderer alive (the defect this work exists for). A table edit that makes Medium heavier than High fails here.
    /// </summary>
    public class QualityTableTests
    {
        [Test]
        public void EveryNumericBudgetIsMonotonicFromLowToHigh()
        {
            AssertLadder(QualityTier.Low, QualityTier.Medium);
            AssertLadder(QualityTier.Medium, QualityTier.High);
        }

        static void AssertLadder(QualityTier lower, QualityTier higher)
        {
            QualityBudget a = QualityTable.For(lower);
            QualityBudget b = QualityTable.For(higher);
            string name = QualityPreference.Label(lower) + " -> " + QualityPreference.Label(higher);

            Assert.LessOrEqual(a.ShadowCascadeCount, b.ShadowCascadeCount, name + ": cascades");
            Assert.LessOrEqual(a.ShadowDistanceMetres, b.ShadowDistanceMetres, name + ": shadow distance");
            Assert.LessOrEqual(a.ShadowmapResolution, b.ShadowmapResolution, name + ": shadow map");
            Assert.LessOrEqual(a.MsaaSampleCount, b.MsaaSampleCount, name + ": msaa");
            Assert.LessOrEqual(a.BloomIntensity, b.BloomIntensity, name + ": bloom");
            Assert.LessOrEqual(a.RenderScale, b.RenderScale, name + ": render scale");
            Assert.LessOrEqual(a.TextureMipLimitPixels, b.TextureMipLimitPixels, name + ": texture mip limit");
            Assert.LessOrEqual(a.ChunkRadiusRings, b.ChunkRadiusRings, name + ": chunk radius");
            Assert.LessOrEqual(a.MaxResidentChunks, b.MaxResidentChunks, name + ": resident chunk ceiling");

            // Mips skipped run the other way: a better tier drops fewer mips.
            Assert.GreaterOrEqual(a.TextureMipSkip, b.TextureMipSkip, name + ": mips skipped");

            // Ambient occlusion is the one boolean row, so compare it as 0/1 to keep the ladder honest.
            Assert.LessOrEqual(a.SsaoEnabled ? 1 : 0, b.SsaoEnabled ? 1 : 0, name + ": ssao");
        }

        [Test]
        public void LowIsTheTierThatKeepsASoftwareRendererAlive()
        {
            QualityBudget low = QualityTable.For(QualityTier.Low);

            Assert.AreEqual(1, low.ShadowCascadeCount, "one cascade");
            Assert.AreEqual(60f, low.ShadowDistanceMetres, 0.001f, "shadows stop at ~60 m");
            Assert.AreEqual(0, low.MsaaSampleCount, "no MSAA");
            Assert.IsFalse(low.SsaoEnabled, "no SSAO");
            Assert.AreEqual(0f, low.BloomIntensity, 0.0001f, "no bloom");
            Assert.AreEqual(0.75f, low.RenderScale, 0.0001f, "three quarters of the pixels");
            Assert.AreEqual(256, low.TextureMipLimitPixels, "textures cap at 256 px");
            Assert.AreEqual(3, low.TextureMipSkip, "a 2048 texture loses three mips");
            Assert.AreEqual(1, low.ChunkRadiusRings, "one ring, i.e. 3x3 chunks");
            Assert.AreEqual(3, 2 * low.ChunkRadiusRings + 1, "the ring really is 3x3");
        }

        [Test]
        public void HighIsTheShippedPipelineAndLowActuallyCostsLess()
        {
            QualityBudget high = QualityTable.For(QualityTier.High);
            QualityBudget low = QualityTable.For(QualityTier.Low);

            Assert.AreEqual(4, high.ShadowCascadeCount);
            Assert.AreEqual(180f, high.ShadowDistanceMetres, 0.001f);
            Assert.AreEqual(2048, high.ShadowmapResolution);
            Assert.AreEqual(4, high.MsaaSampleCount);
            Assert.IsTrue(high.SsaoEnabled);
            Assert.AreEqual(1f, high.RenderScale, 0.0001f);
            Assert.AreEqual(0.4f, high.BloomIntensity, 0.0001f, "High keeps the shipped bloom strength");

            Assert.Less(low.ShadowCascadeCount, high.ShadowCascadeCount);
            Assert.Less(low.ShadowDistanceMetres, high.ShadowDistanceMetres);
            Assert.Less(low.RenderScale, high.RenderScale);
            Assert.Less(low.TextureMipLimitPixels, high.TextureMipLimitPixels);
            Assert.Less(low.MsaaSampleCount, high.MsaaSampleCount);
        }

        [Test]
        public void ResidentCeilingCoversTheRingItAsksFor()
        {
            foreach (QualityTier tier in new[] { QualityTier.Low, QualityTier.Medium, QualityTier.High })
            {
                QualityBudget budget = QualityTable.For(tier);
                int cells = 2 * budget.ChunkRadiusRings + 1;
                Assert.GreaterOrEqual(budget.MaxResidentChunks, cells * cells,
                    QualityPreference.Label(tier) + ": the ceiling must hold the whole ring, or the border thrashes");
            }
        }

        [Test]
        public void MipSkipConvertsAPixelLimitIntoDroppedMips()
        {
            Assert.AreEqual(0, QualityTable.MipSkipFor(QualityTable.ReferenceTextureEdge));
            Assert.AreEqual(1, QualityTable.MipSkipFor(1024));
            Assert.AreEqual(2, QualityTable.MipSkipFor(512));
            Assert.AreEqual(3, QualityTable.MipSkipFor(256));
            Assert.AreEqual(3, QualityTable.MipSkipFor(300), "a limit between powers of two rounds down, never over budget");
            Assert.AreEqual(0, QualityTable.MipSkipFor(0), "no limit means no skip");
            Assert.AreEqual(0, QualityTable.MipSkipFor(4096), "a limit above the reference drops nothing");
        }

        [Test]
        public void NextWalksTheLadderAndWraps()
        {
            Assert.AreEqual(QualityTier.Medium, QualityTable.Next(QualityTier.Low));
            Assert.AreEqual(QualityTier.High, QualityTable.Next(QualityTier.Medium));
            Assert.AreEqual(QualityTier.Low, QualityTable.Next(QualityTier.High));
            Assert.AreEqual(3, QualityTable.TierCount);
        }
    }

    /// <summary>
    /// Proves the applier's mapping through the seam: a recording target, no pipeline, no play mode. The expected values
    /// come from the table, and the table itself is pinned above, so the two tests together catch a typo on either side.
    /// </summary>
    public class QualityApplierTests
    {
        sealed class RecordingTarget : IQualityTarget
        {
            public int ShadowCalls;
            public int Cascades = -1;
            public float Distance = -1f;
            public int Resolution = -1;
            public int MsaaCalls;
            public int Msaa = -1;
            public int SsaoCalls;
            public bool Ssao;
            public int BloomCalls;
            public float Bloom = -1f;
            public int ScaleCalls;
            public float Scale = -1f;
            public int MipCalls;
            public int MipLimit = -1;
            public int ChunkCalls;
            public int Radius = -1;
            public int MaxResident = -1;

            public void ApplyShadows(int cascadeCount, float distanceMetres, int resolution)
            {
                ShadowCalls++;
                Cascades = cascadeCount;
                Distance = distanceMetres;
                Resolution = resolution;
            }

            public void ApplyMsaa(int sampleCount)
            {
                MsaaCalls++;
                Msaa = sampleCount;
            }

            public void ApplySsao(bool enabled)
            {
                SsaoCalls++;
                Ssao = enabled;
            }

            public void ApplyBloom(float intensity)
            {
                BloomCalls++;
                Bloom = intensity;
            }

            public void ApplyRenderScale(float scale)
            {
                ScaleCalls++;
                Scale = scale;
            }

            public void ApplyTextureMipLimit(int limitPixels)
            {
                MipCalls++;
                MipLimit = limitPixels;
            }

            public void ApplyChunkBudget(int radiusRings, int maxResidentChunks)
            {
                ChunkCalls++;
                Radius = radiusRings;
                MaxResident = maxResidentChunks;
            }
        }

        sealed class MemoryStore : IQualityStore
        {
            readonly Dictionary<string, string> m_Values = new Dictionary<string, string>();

            public bool TryGet(string key, out string value) => m_Values.TryGetValue(key, out value);

            public void Set(string key, string value) => m_Values[key] = value;
        }

        [Test]
        public void EveryTierReachesTheTargetExactlyOnceWithTheTablesValues()
        {
            foreach (QualityTier tier in new[] { QualityTier.Low, QualityTier.Medium, QualityTier.High })
            {
                var target = new RecordingTarget();
                var applier = new QualityApplier(target);

                Assert.AreEqual(tier, applier.Apply(tier));
                QualityBudget expected = QualityTable.For(tier);
                string name = QualityPreference.Label(tier);

                Assert.AreEqual(1, target.ShadowCalls, name + ": shadows applied once");
                Assert.AreEqual(expected.ShadowCascadeCount, target.Cascades, name + ": cascades");
                Assert.AreEqual(expected.ShadowDistanceMetres, target.Distance, 0.001f, name + ": distance");
                Assert.AreEqual(expected.ShadowmapResolution, target.Resolution, name + ": shadow map");

                Assert.AreEqual(1, target.MsaaCalls);
                Assert.AreEqual(expected.MsaaSampleCount, target.Msaa, name + ": msaa");

                Assert.AreEqual(1, target.SsaoCalls);
                Assert.AreEqual(expected.SsaoEnabled, target.Ssao, name + ": ssao");

                Assert.AreEqual(1, target.BloomCalls);
                Assert.AreEqual(expected.BloomIntensity, target.Bloom, 0.0001f, name + ": bloom");

                Assert.AreEqual(1, target.ScaleCalls);
                Assert.AreEqual(expected.RenderScale, target.Scale, 0.0001f, name + ": render scale");

                Assert.AreEqual(1, target.MipCalls);
                Assert.AreEqual(expected.TextureMipLimitPixels, target.MipLimit, name + ": mip limit");

                Assert.AreEqual(1, target.ChunkCalls);
                Assert.AreEqual(expected.ChunkRadiusRings, target.Radius, name + ": chunk radius");
                Assert.AreEqual(expected.MaxResidentChunks, target.MaxResident, name + ": resident ceiling");

                Assert.AreEqual(tier, applier.Tier, name + ": tier is reported back");
            }
        }

        [Test]
        public void LowSetsNoSsaoNoBloomOneCascadeAndThreeByThreeChunks()
        {
            var target = new RecordingTarget();
            new QualityApplier(target).Apply(QualityTier.Low);

            Assert.IsFalse(target.Ssao);
            Assert.AreEqual(0f, target.Bloom, 0.0001f);
            Assert.AreEqual(1, target.Cascades);
            Assert.AreEqual(60f, target.Distance, 0.001f);
            Assert.AreEqual(0.75f, target.Scale, 0.0001f);
            Assert.AreEqual(256, target.MipLimit);
            Assert.AreEqual(1, target.Radius);
        }

        [Test]
        public void CycleGoesMediumHighLowAndAppliesEachStep()
        {
            var target = new RecordingTarget();
            var applier = new QualityApplier(target);

            Assert.AreEqual(QualityTier.Medium, applier.Tier, "default tier is Medium");
            Assert.AreEqual(QualityTier.High, applier.Cycle());
            Assert.AreEqual(QualityTable.For(QualityTier.High).ShadowCascadeCount, target.Cascades);
            Assert.AreEqual(QualityTier.Low, applier.Cycle());
            Assert.AreEqual(QualityTable.For(QualityTier.Low).ShadowCascadeCount, target.Cascades);
            Assert.AreEqual(QualityTier.Medium, applier.Cycle());
            Assert.AreEqual(QualityTable.For(QualityTier.Medium).ShadowCascadeCount, target.Cascades);
        }

        [Test]
        public void CycleRemembersTheNewTierForTheNextLoad()
        {
            var store = new MemoryStore();
            var applier = new QualityApplier(new RecordingTarget(), store);

            applier.Cycle(); // Medium -> High
            Assert.IsTrue(store.TryGet(QualityPreference.PrefsKey, out string stored));
            Assert.AreEqual("high", stored, "F2 is a player choice, so it is remembered");

            applier.Cycle(); // High -> Low
            Assert.IsTrue(store.TryGet(QualityPreference.PrefsKey, out stored));
            Assert.AreEqual("low", stored);
        }

        [Test]
        public void UnknownQueryDoesNotOverwriteTheSavedTierThroughTheApplier()
        {
            var store = new MemoryStore();
            store.Set(QualityPreference.PrefsKey, "high");

            var applier = new QualityApplier(new RecordingTarget(), store);

            Assert.AreEqual(QualityTier.Medium, applier.ApplyFromUrl("https://webgl.example.app/?q=ultra"));
            Assert.IsTrue(store.TryGet(QualityPreference.PrefsKey, out string stored));
            Assert.AreEqual("high", stored, "a bad link must not silently replace the remembered tier with Medium");
        }

        [Test]
        public void ApplyFromUrlUsesTheQueryThenFallsBackToWhatWasRemembered()
        {
            var store = new MemoryStore();
            var first = new QualityApplier(new RecordingTarget(), store);

            Assert.AreEqual(QualityTier.Low, first.ApplyFromUrl("https://webgl.example.app/?q=low"));
            Assert.AreEqual(QualityTier.Low, first.Tier);

            // A fresh applier with no query in the URL must come back on the remembered tier, not on Medium.
            var target = new RecordingTarget();
            var second = new QualityApplier(target, store);
            Assert.AreEqual(QualityTier.Low, second.ApplyFromUrl("https://webgl.example.app/"));
            Assert.AreEqual(1, target.Cascades, "the remembered Low tier was applied to the new target");
        }

        [Test]
        public void ApplyFromUrlWithNoQueryAndNoStoreLeavesMediumLive()
        {
            var target = new RecordingTarget();
            var applier = new QualityApplier(target, new MemoryStore());

            Assert.AreEqual(QualityTier.Medium, applier.ApplyFromUrl("https://webgl.example.app/"));
            Assert.AreEqual(QualityTable.For(QualityTier.Medium).ShadowCascadeCount, target.Cascades);
        }
    }
}
