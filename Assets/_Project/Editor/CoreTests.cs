using NUnit.Framework;
using OpenCity.Core;

namespace OpenCity.Editor.Tests
{
    public class CoreTests
    {
        [TearDown]
        public void TearDown() => Services.Clear();

        [Test]
        public void ServiceRegistryRoundTrips()
        {
            var clock = new WorldClock();
            Services.Register(clock);
            Assert.AreSame(clock, Services.Get<WorldClock>());
        }

        [Test]
        public void WorldClockWrapsAtDayLength()
        {
            var clock = new WorldClock { DayLengthSeconds = 10f };
            clock.Tick(12f);
            Assert.Less(clock.NormalizedTime, 1f);
            Assert.Greater(clock.NormalizedTime, 0f);
        }
    }
}
