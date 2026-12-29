using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using ResortEmpire.Gameplay.Integration;
using ResortEmpire.Gameplay.Vip;
using UnityEditor;
using UnityEngine;

namespace ResortEmpire.Gameplay.Tests
{
    public sealed class VipContentConfigTests
    {
        private const string VipAssetPath = "Assets/_ResortEmpire/Data/Vip/PlaceholderVipGuests.asset";
        private const string EconomyAssetPath = "Assets/_ResortEmpire/Data/Progression/DemoEconomy.asset";

        private static readonly VipGuestType[] AllTypes =
            { VipGuestType.TravelBlogger, VipGuestType.WeddingCouple, VipGuestType.Investor, VipGuestType.Influencer };

        private static VipContentConfig LoadAuthoredContent()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ResortVipConfig>(VipAssetPath);
            Assert.That(asset, Is.Not.Null, "The VIP configuration asset is missing.");
            return asset.CreateRuntimeConfig();
        }

        [Test]
        public void AuthoredAssetLoadsAllFourVipTypes()
        {
            var content = LoadAuthoredContent();

            Assert.That(content.Guests.Select(guest => guest.Type), Is.EquivalentTo(AllTypes));
            Assert.That(content.Guests.Select(guest => guest.Id), Is.Unique);
            foreach (var type in AllTypes)
            {
                var guest = content.Get(type);
                Assert.That(guest.DisplayName, Is.Not.Empty, type.ToString());
                Assert.That(guest.Difficulty, Is.Not.EqualTo(VipDifficulty.Unset), type.ToString());
                Assert.That(guest.VisitDurationSeconds, Is.GreaterThan(0), type.ToString());
            }
        }

        [Test]
        public void AuthoredAssetIsMarkedAsPlaceholderContent()
        {
            var content = LoadAuthoredContent();

            Assert.That(content.IsPlaceholderContent, Is.True,
                "Remove the placeholder flag only after the approved VIP content tables replace the values.");
            Assert.That(content.Guests.All(guest => guest.Description.StartsWith("[PLACEHOLDER]")), Is.True);
        }

        [Test]
        public void EveryVipTypeHasThreeMainAndOneBonusRequestWithUniqueIds()
        {
            foreach (var guest in LoadAuthoredContent().Guests)
            {
                Assert.That(guest.MainRequests.Count(), Is.EqualTo(3), guest.Id);
                Assert.That(guest.BonusRequest.IsBonus, Is.True, guest.Id);
                Assert.That(guest.Requests.Select(request => request.Id), Is.Unique, guest.Id);
                Assert.That(guest.GetRequest(guest.BonusRequest.Id), Is.SameAs(guest.BonusRequest));
            }
        }

        [Test]
        public void RequestsDescribeBuildingStaffMaterialsAndDecorRequirements()
        {
            var requests = LoadAuthoredContent().Guests.SelectMany(guest => guest.Requests).ToArray();

            Assert.That(requests.All(request => request.Venue != VipVenue.Unset), Is.True);
            Assert.That(requests.Any(request => VipVenues.TryGetWaveBuilding(request.Venue, out _)), Is.True);
            Assert.That(requests.Any(request => request.RequiredManagers.Any()), Is.True);
            Assert.That(requests.Any(request => request.RequiredSpecialists.Any()), Is.True);
            Assert.That(requests.Any(request => request.MaterialsRequired > 0), Is.True);
            Assert.That(requests.Any(request => request.RequiredDecor.Length > 0), Is.True);
            Assert.That(requests.All(request => request.ProcessingSeconds > 0
                && request.SatisfactionWeight > 0 && request.UnpreparedQualityCap > 0), Is.True);
        }

        [Test]
        public void AtLeastTwoVipTypesRequireSpa()
        {
            var spaGuests = LoadAuthoredContent().Guests.Count(guest => guest.RequiresSpa);

            Assert.That(spaGuests, Is.GreaterThanOrEqualTo(VipContentConfig.MinimumSpaGuestTypes));
        }

        [Test]
        public void VipTypesHaveDifferentRequirements()
        {
            var signatures = LoadAuthoredContent().Guests.Select(guest => string.Join(";", guest.Requests.Select(request =>
                $"{request.Kind}:{request.Venue}:{string.Join(",", request.RequiredStaff)}:{request.MaterialsRequired}:{string.Join(",", request.RequiredDecor)}")));

            Assert.That(signatures, Is.Unique);
        }

        [Test]
        public void StaffRolesSeparateManagersFromSpecialists()
        {
            foreach (var manager in new[] { VipStaffRole.Receptionist, VipStaffRole.Chef, VipStaffRole.Bartender, VipStaffRole.Lifeguard, VipStaffRole.Bellhop })
            {
                Assert.That(VipStaffRoles.CategoryOf(manager), Is.EqualTo(VipStaffCategory.Manager), manager.ToString());
                Assert.That(VipStaffRoles.TryGetManagedBuilding(manager, out _), Is.True, manager.ToString());
            }

            foreach (var specialist in new[] { VipStaffRole.Butler, VipStaffRole.Captain })
            {
                Assert.That(VipStaffRoles.CategoryOf(specialist), Is.EqualTo(VipStaffCategory.Specialist), specialist.ToString());
                Assert.That(VipStaffRoles.TryGetManagedBuilding(specialist, out _), Is.False, specialist.ToString());
            }

            Assert.That(Enum.GetNames(typeof(VipStaffRole)), Has.None.Contains("Worker"));
            Assert.That(typeof(VipRequestDefinition).GetFields().Select(field => field.Name), Has.None.Contains("Worker"));
        }

        [Test]
        public void ValidContentPassesValidation()
        {
            Assert.DoesNotThrow(() => CreateValidContent().Validate());
        }

        [Test]
        public void RuntimeCopyDoesNotShareDataWithTheSource()
        {
            var source = CreateValidContent();
            var copy = source.Copy();

            copy.Guests[0].DisplayName = "Changed";
            copy.Guests[0].Requests[0].RequiredStaff[0] = VipStaffRole.Captain;
            copy.Guests[0].Requests[0].RequiredDecor[0] = "changed";

            Assert.That(source.Guests[0].DisplayName, Is.EqualTo("Guest TravelBlogger"));
            Assert.That(source.Guests[0].Requests[0].RequiredStaff[0], Is.EqualTo(VipStaffRole.Chef));
            Assert.That(source.Guests[0].Requests[0].RequiredDecor[0], Is.EqualTo("decor"));
        }

        [Test]
        public void AssetWithoutContentIsRejected()
        {
            var asset = ScriptableObject.CreateInstance<ResortVipConfig>();
            try
            {
                // Unity may leave the field null or fill it with an empty instance. Either way it must fail.
                Assert.That(() => asset.CreateRuntimeConfig(),
                    Throws.InstanceOf<ArgumentException>().Or.InstanceOf<InvalidOperationException>());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }

        private static readonly (string Name, Action<VipContentConfig> Break)[] InvalidCases =
        {
            ("no guests", content => content.Guests = null),
            ("missing VIP type", content => content.Guests = content.Guests.Take(3).ToArray()),
            ("duplicate VIP type", content => content.Guests[1].Type = VipGuestType.TravelBlogger),
            ("unset VIP type", content => content.Guests[0].Type = VipGuestType.Unset),
            ("unknown VIP type", content => content.Guests[0].Type = (VipGuestType)99),
            ("duplicate VIP id", content => content.Guests[1].Id = content.Guests[0].Id),
            ("empty VIP id", content => content.Guests[0].Id = " "),
            ("missing display name", content => content.Guests[0].DisplayName = null),
            ("unset difficulty", content => content.Guests[0].Difficulty = VipDifficulty.Unset),
            ("negative arrival notice", content => content.Guests[0].ArrivalNoticeSeconds = -1),
            ("zero visit duration", content => content.Guests[0].VisitDurationSeconds = 0),
            ("NaN visit duration", content => content.Guests[0].VisitDurationSeconds = double.NaN),
            ("no requests", content => content.Guests[0].Requests = null),
            ("null request", content => content.Guests[0].Requests[1] = null),
            ("only two main requests", content => content.Guests[0].Requests = content.Guests[0].Requests.Skip(1).ToArray()),
            ("four main requests", content => content.Guests[0].Requests[3].Kind = VipRequestKind.Main),
            ("two bonus requests", content => content.Guests[0].Requests[0].Kind = VipRequestKind.Bonus),
            ("unset request kind", content => content.Guests[0].Requests[0].Kind = VipRequestKind.Unset),
            ("duplicate request id", content => content.Guests[0].Requests[1].Id = content.Guests[0].Requests[0].Id),
            ("empty request id", content => content.Guests[0].Requests[0].Id = ""),
            ("missing request title", content => content.Guests[0].Requests[0].Title = " "),
            ("unset venue", content => content.Guests[0].Requests[0].Venue = VipVenue.Unset),
            ("unknown venue", content => content.Guests[0].Requests[0].Venue = (VipVenue)42),
            ("negative Materials", content => content.Guests[0].Requests[0].MaterialsRequired = -1),
            ("missing staff list", content => content.Guests[0].Requests[0].RequiredStaff = null),
            ("unset staff role", content => content.Guests[0].Requests[0].RequiredStaff = new[] { VipStaffRole.Unset }),
            ("unknown staff role", content => content.Guests[0].Requests[0].RequiredStaff = new[] { (VipStaffRole)50 }),
            ("duplicate staff role", content => content.Guests[0].Requests[0].RequiredStaff = new[] { VipStaffRole.Chef, VipStaffRole.Chef }),
            ("missing decor list", content => content.Guests[0].Requests[0].RequiredDecor = null),
            ("empty decor id", content => content.Guests[0].Requests[0].RequiredDecor = new[] { "" }),
            ("duplicate decor id", content => content.Guests[0].Requests[0].RequiredDecor = new[] { "arch", "arch" }),
            ("zero processing time", content => content.Guests[0].Requests[0].ProcessingSeconds = 0),
            ("processing longer than visit", content => content.Guests[0].Requests[0].ProcessingSeconds = 1000),
            ("zero satisfaction weight", content => content.Guests[0].Requests[0].SatisfactionWeight = 0),
            ("infinite satisfaction weight", content => content.Guests[0].Requests[0].SatisfactionWeight = double.PositiveInfinity),
            ("zero quality cap", content => content.Guests[0].Requests[0].UnpreparedQualityCap = 0),
            ("quality cap above one", content => content.Guests[0].Requests[0].UnpreparedQualityCap = 1.5),
            ("fewer than two Spa VIP types", content => content.Guests[1].Requests[0].Venue = VipVenue.Restaurant)
        };

        private static string[] InvalidCaseNames => InvalidCases.Select(invalid => invalid.Name).ToArray();

        [TestCaseSource(nameof(InvalidCaseNames))]
        public void InvalidOrMissingContentIsRejected(string caseName)
        {
            var content = CreateValidContent();
            InvalidCases.Single(invalid => invalid.Name == caseName).Break(content);

            Assert.Throws<ArgumentException>(() => content.Validate(), caseName);
            Assert.Throws<ArgumentException>(() => content.Copy(), caseName);
        }

        [Test]
        public void SpaStaysOutOfOrdinaryWaveContent()
        {
            Assert.That(Enum.GetNames(typeof(BuildingId)), Is.EqualTo(new[] { "Reception", "Restaurant", "BeachBar", "Pool", "Bungalows" }));
            Assert.That(Enum.GetNames(typeof(NeedType)), Has.None.Contains("Spa"));
            Assert.That(VipVenues.TryGetWaveBuilding(VipVenue.Spa, out _), Is.False);
        }

        [Test]
        public void VipContentDoesNotChangeWaveConfiguration()
        {
            var economy = AssetDatabase.LoadAssetAtPath<ResortEconomyConfig>(EconomyAssetPath);
            var before = economy.CreateRuntimeConfig();
            LoadAuthoredContent();
            var after = economy.CreateRuntimeConfig();

            Assert.That(after.ScriptedWaves, Is.EqualTo(before.ScriptedWaves));
            Assert.That(after.BaseDemand, Is.EqualTo(before.BaseDemand));
            Assert.That(after.InitialWorkers, Is.EqualTo(before.InitialWorkers));

            var vipAssembly = File.ReadAllText("Assets/_ResortEmpire/Scripts/Vip/ResortEmpire.Gameplay.Vip.asmdef");
            Assert.That(vipAssembly, Does.Not.Contain("ResortEmpire.Gameplay.Waves"));
            Assert.That(vipAssembly, Does.Not.Contain("ResortEmpire.Gameplay.Progression"));
        }

        /// <summary>Four valid guests. The first and second each have one Spa request.</summary>
        private static VipContentConfig CreateValidContent() => new VipContentConfig
        {
            IsPlaceholderContent = true,
            Guests = AllTypes.Select(type => new VipGuestDefinition
            {
                Type = type,
                Id = $"vip.{type}",
                DisplayName = $"Guest {type}",
                Description = "Test guest.",
                Promise = "Test promise.",
                Difficulty = VipDifficulty.Normal,
                ArrivalNoticeSeconds = 10,
                VisitDurationSeconds = 120,
                Requests = new[]
                {
                    Request("first", VipRequestKind.Main, type <= VipGuestType.WeddingCouple ? VipVenue.Spa : VipVenue.Restaurant),
                    Request("second", VipRequestKind.Main, VipVenue.Pool),
                    Request("third", VipRequestKind.Main, VipVenue.Bungalows),
                    Request("bonus", VipRequestKind.Bonus, VipVenue.BeachBar)
                }
            }).ToArray()
        };

        private static VipRequestDefinition Request(string id, VipRequestKind kind, VipVenue venue) => new VipRequestDefinition
        {
            Id = id,
            Title = id,
            Description = "Test request.",
            Kind = kind,
            Venue = venue,
            RequiredStaff = new[] { VipStaffRole.Chef },
            MaterialsRequired = 1,
            RequiredDecor = new[] { "decor" },
            ProcessingSeconds = 20,
            SatisfactionWeight = 1,
            UnpreparedQualityCap = 0.5
        };
    }
}
