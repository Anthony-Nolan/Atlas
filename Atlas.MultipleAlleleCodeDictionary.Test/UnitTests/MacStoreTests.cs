using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Atlas.MultipleAlleleCodeDictionary.Services;
using AutoFixture;
using AwesomeAssertions;
using NUnit.Framework;

namespace Atlas.MultipleAlleleCodeDictionary.Test.UnitTests
{
    [TestFixture]
    internal class MacStoreTests
    {
        private Fixture fixture;
        private IMacStore macStore;

        [SetUp]
        public void SetUp()
        {
            fixture = new Fixture();
            macStore = new MacStore();
        }

        [Test]
        public void TryGetMac_WhenMacAdded_ReturnsAddedMac()
        {
            var code = fixture.Create<string>();
            var mac = fixture.Create<MacValue>();

            macStore.AddMac(code, mac);

            macStore.TryGetMac(code, out var fetchedMac).Should().BeTrue();
            fetchedMac.Should().Be(mac);
        }

        [Test]
        public void TryGetMac_WhenMacNotAdded_ReturnsFalse()
        {
            macStore.AddMac(fixture.Create<string>(), fixture.Create<MacValue>());

            macStore.TryGetMac(fixture.Create<string>(), out _).Should().BeFalse();
        }

        [Test]
        public void AddMac_WhenMacAlreadyPresent_OverwritesIt()
        {
            var code = fixture.Create<string>();
            var latestMac = fixture.Create<MacValue>();

            macStore.AddMac(code, fixture.Create<MacValue>());
            macStore.AddMac(code, latestMac);

            macStore.TryGetMac(code, out var fetchedMac);
            fetchedMac.Should().Be(latestMac);
            macStore.Count.Should().Be(1);
        }

        [TestCase("01:01/01:02/02:01/02:03N", false, TestName = "Specific MAC")]
        [TestCase("01/02/03/05", true, TestName = "Generic MAC")]
        [TestCase("01:01", false, TestName = "One allele")]
        [TestCase("", true, TestName = "Empty HLA")]
        [TestCase("01:01//02:01", false, TestName = "Empty allele between separators")]
        [TestCase("01:01/", false, TestName = "Trailing separator")]
        [TestCase(null, false, TestName = "No HLA")]
        public void TryGetMac_ReturnsTheHlaExactlyAsAdded(string hla, bool isGeneric)
        {
            var mac = new MacValue(hla, isGeneric);

            macStore.AddMac("AB", mac);

            macStore.TryGetMac("AB", out var fetchedMac).Should().BeTrue();
            fetchedMac.Should().Be(mac);
        }

        [Test]
        public void AddMac_HoldsEachDistinctAlleleOnce()
        {
            // The compact form: alleles that many MACs share are held once.
            macStore.AddMac("AB", new MacValue("01:01/01:02", false));
            macStore.AddMac("AC", new MacValue("01:02/01:03", false));
            macStore.AddMac("AD", new MacValue("01:01/01:03", false));

            ((MacStore)macStore).TokenCount.Should().Be(3);
        }

        [Test]
        public void TryGetMac_WhenTheTokenTableIsFull_StillReturnsTheHlaOfANewMacExactlyAsAdded()
        {
            var allTokens = string.Join("/", Enumerable.Range(0, MacStore.MaxTokenCount).Select(i => $"t{i}"));
            macStore.AddMac("FULL", new MacValue(allTokens, false));
            var mac = new MacValue("01:01/new:allele", false);

            macStore.AddMac("AB", mac);

            ((MacStore)macStore).TokenCount.Should().Be(MacStore.MaxTokenCount);
            macStore.TryGetMac("AB", out var fetchedMac).Should().BeTrue();
            fetchedMac.Should().Be(mac);
            macStore.TryGetMac("FULL", out var fullMac).Should().BeTrue();
            fullMac.Hla.Should().Be(allTokens);
        }

        [Test]
        public async Task TryGetMac_WhenMacsAreAddedAndReadConcurrently_ReturnsEachHlaExactlyAsAdded()
        {
            // The token table grows while other threads read MACs that use it.
            const int macCount = 5000;
            var macsByCode = Enumerable.Range(0, macCount).ToDictionary(
                i => $"M{i}",
                i => new MacValue(string.Join("/", Enumerable.Range(i, 5).Select(j => $"{j % 97:00}:{j}")), i % 2 == 0));

            await Task.WhenAll(macsByCode.Select(kvp => Task.Run(() =>
            {
                macStore.AddMac(kvp.Key, kvp.Value);
                macStore.TryGetMac(kvp.Key, out var fetched).Should().BeTrue();
                fetched.Should().Be(kvp.Value);
            })));

            foreach (var (code, mac) in macsByCode)
            {
                macStore.TryGetMac(code, out var fetched).Should().BeTrue();
                fetched.Should().Be(mac);
            }
        }

        [Test]
        public async Task WarmOnce_RunsWarmAction()
        {
            var warmCount = 0;

            await macStore.WarmOnce(() =>
            {
                warmCount++;
                return Task.CompletedTask;
            });

            warmCount.Should().Be(1);
        }

        [Test]
        public async Task WarmOnce_WhenCalledRepeatedly_RunsWarmActionOnlyOnce()
        {
            var warmCount = 0;

            Task Warm()
            {
                warmCount++;
                return Task.CompletedTask;
            }

            await macStore.WarmOnce(Warm);
            await macStore.WarmOnce(Warm);
            await macStore.WarmOnce(Warm);

            warmCount.Should().Be(1);
        }

        [Test]
        public async Task WarmOnce_WhenCalledConcurrently_RunsWarmActionOnlyOnce()
        {
            var warmCount = 0;

            async Task Warm()
            {
                Interlocked.Increment(ref warmCount);
                await Task.Delay(20);
            }

            await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => macStore.WarmOnce(Warm))));

            warmCount.Should().Be(1);
        }

        [Test]
        public async Task WarmOnce_WhenWarmActionThrows_AllowsARetry()
        {
            var warmCount = 0;

            Task Warm()
            {
                warmCount++;
                throw new Exception(fixture.Create<string>());
            }

            var act = () => macStore.WarmOnce(Warm);

            await act.Should().ThrowAsync<Exception>();
            await act.Should().ThrowAsync<Exception>();

            warmCount.Should().Be(2);
        }
    }
}
