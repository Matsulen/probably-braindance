using System;
using System.Collections.Generic;

namespace BraindanceExpansion
{
    internal static class CashOnlyEditorService
    {
        internal const string EditorId = "braindance_expansion.editor_service_v1";
        internal const string ApprenticeId = "braindance_expansion.apprentice_service_v1";
        internal const string CopyLicenseId = "braindance_expansion.copy_license_v1";
        private const string CopyLicenseMigrationKey = "copy_license_migration_v1";
        internal const string BaseTab = "";
        internal const string EditingGroup = "braindance_expansion.editing_group";
        internal const string EditorIcon = ExpansionMod.Id + ":wild-braindance-service-editor-h";
        internal const string CopyLicenseIcon = ExpansionMod.Id + ":wild-braindance-service-copy-license";
        internal const string ApprenticeIcon = ExpansionMod.Id + ":bd-apprentice";
        internal const string UpperIcon = ExpansionMod.Id + ":wild-braindance-service-upper-h";
        internal const string DarkIcon = ExpansionMod.Id + ":wild-braindance-service-dark-h";

        private static bool available;
        private static bool apprenticeAvailable;
        private static bool copyLicenseAvailable;
        private static bool subscribed;
        private static bool failedOnce;
        private static ModLog? log;
        private static readonly List<string> linkedServices = new List<string>(5);
        private static NewGameData.StartType[]? shopOwners;

        internal static bool EditorUnlocked => available && PlayerStore.HasInstance &&
            ModHelper.IsNetworkUpgradeUnlocked(EditorId);
        internal static bool CopyLicenseUnlocked => copyLicenseAvailable && PlayerStore.HasInstance &&
            ModHelper.IsNetworkUpgradeUnlocked(CopyLicenseId);
        internal static bool ApprenticeUnlocked => apprenticeAvailable && PlayerStore.HasInstance &&
            ModHelper.IsNetworkUpgradeUnlocked(ApprenticeId);

        internal static void Enable(ModLog? suppliedLog)
        {
            log = suppliedLog;
            available = apprenticeAvailable = copyLicenseAvailable = false;
            subscribed = false;
            failedOnce = false;

            // In 1.0.1.5 AddNetworkUpgrade probes PlayerStore.Instance, whose getter
            // creates a premature store at the title page. The native run must exist first.
            ModHook.OnGameLoadedLate += EnsureReadyAndDeliver;
            ModHook.OnNewGameStarted += NewRunReady;
            ModHook.OnShutterOpenedLate += EnsureReadyAndDeliver;
        }

        internal static void Disable()
        {
            available = apprenticeAvailable = copyLicenseAvailable = false;
            ModHook.OnGameLoadedLate -= EnsureReadyAndDeliver;
            ModHook.OnNewGameStarted -= NewRunReady;
            ModHook.OnShutterOpenedLate -= EnsureReadyAndDeliver;
            UnlinkProfession();
            if (subscribed) ModHelper.RemoveNetworkUpgrades(ExpansionMod.Id);
            subscribed = false;

            log = null;
        }

        // These native lookup tables are shared across saves. Only remove entries we
        // added, leaving foreign registrations and the player's purchase history intact.
        private static void UnlinkProfession()
        {
            foreach (var id in linkedServices)
                if (SpecialistHelper.UpgradeGroups.TryGetValue(id, out var group) && group == EditingGroup)
                    SpecialistHelper.UpgradeGroups.Remove(id);
            linkedServices.Clear();
            if (shopOwners != null && SpecialistHelper.GroupOwners.TryGetValue(EditingGroup, out var owners) &&
                ReferenceEquals(owners, shopOwners))
                SpecialistHelper.GroupOwners.Remove(EditingGroup);
            shopOwners = null;
        }

        private static void NewRunReady(string ignored) => EnsureReadyAndDeliver();

        private static string GroupTitle() => ExpansionMod.L("wild_braindance_editing_group");

        private static void EnsureReadyAndDeliver()
        {
            if (!PlayerStore.HasInstance) return;
            var store = PlayerStore.Instance;
            if (!EditorServiceRules.MayRegisterAuthorsUpgrade(PlayerStore.HasInstance, store.networkUpgrade != null)) return;
            try
            {
                var upgrades = store.networkUpgrade;
                if (upgrades == null) return;
                UnlinkProfession();
                // The native layout builds one three-column chain and one two-column chain.
                apprenticeAvailable = Register(upgrades, ApprenticeId, EditorServiceRules.ApprenticeIntroduction,
                    "apprentice_service_name", "apprentice_service_cash_desc", ApprenticeIcon, OnNewApprenticeUnlock);
#if BRAINDANCE_ACTORS
                if (apprenticeAvailable && Register(upgrades, ActorAppointments.UpperId, EditorServiceRules.UpperIntroduction,
                    "actor_upper_service", "actor_upper_unlock", UpperIcon, () => ActorAppointments.ScheduleFirst(ActorTier.Upper), ApprenticeId))
                    Register(upgrades, ActorAppointments.DarkId, EditorServiceRules.DarkIntroduction,
                        "actor_dark_service", "actor_dark_unlock", DarkIcon, () => ActorAppointments.ScheduleFirst(ActorTier.Dark), ActorAppointments.UpperId);
#endif
                bool wasAvailable = available;
                available = Register(upgrades, EditorId, EditorServiceRules.EditorIntroduction,
                    "editor_service_name", "editor_service_cash_desc", EditorIcon, OnNewEditorUnlock);
                copyLicenseAvailable = available && Register(upgrades, CopyLicenseId, EditorServiceRules.CopyLicenseIntroduction,
                    "copy_license_service_name", "copy_license_service_desc", CopyLicenseIcon, () => CopyLicenseDocument.TryDeliver(CopyLicenseUnlocked), EditorId);
                if (copyLicenseAvailable) MigrateCopyLicense();

                // All mod scenarios share MODDED. Only the actual shop start owns this
                // profession. A paid apprentice kit still counts as a cross-profession unlock.
                if (linkedServices.Count != 0 && ModHelper.IsStartingScenario(BraindanceSpecialization.Id))
                {
                    var owners = new[] { store.startType };
                    if (SpecialistHelper.GroupOwners.TryAdd(EditingGroup, owners)) shopOwners = owners;
                }

                if (available && !wasAvailable)
                    log?.Log("Braindance editor service registered after native store initialized.");
                // A new specialty shop already received the apprentice kit. Previous editor
                // purchases retain actor access without firing another unlock or handing out a kit.
                if (apprenticeAvailable && !ApprenticeUnlocked &&
                    (BraindanceSpecialization.KitStarted || (EditorUnlocked && EditorStarterGrant.LegacyPurchase)))
                    NetworkUpgrade.MarkUnlockedSilently(ApprenticeId);
                TryDeliver();
            }
            catch (Exception e)
            {
                UnlinkProfession();
                available = apprenticeAvailable = copyLicenseAvailable = false;
                if (!failedOnce)
                {
                    failedOnce = true;
                    log?.Warning("Braindance editor service not ready; stock and phone remain independent: " + e.GetType().Name);
                }
            }
        }

        private static void OnNewApprenticeUnlock()
        {
            BraindanceSpecialization.StartApprenticeKit();
            TryDeliver();
        }

        private static void MigrateCopyLicense()
        {
            // Mark each save once, before a new purchase can be mistaken for an old entitlement.
            int evaluated = ModHelper.GetModDataInt(ExpansionMod.Id, CopyLicenseMigrationKey, 0);
            if (evaluated == 0)
            {
                if (EditorUnlocked && !CopyLicenseUnlocked)
                    NetworkUpgrade.MarkUnlockedSilently(CopyLicenseId);
                ModHelper.SetModDataInt(ExpansionMod.Id, CopyLicenseMigrationKey, EditorUnlocked ? 2 : 1);
            }
            else if (evaluated == 2 && EditorUnlocked && !CopyLicenseUnlocked)
                NetworkUpgrade.MarkUnlockedSilently(CopyLicenseId);
        }

        private static void OnNewEditorUnlock()
        {
            if (ModHelper.GetModDataInt(ExpansionMod.Id, CopyLicenseMigrationKey, 0) == 0)
                ModHelper.SetModDataInt(ExpansionMod.Id, CopyLicenseMigrationKey, 1);
            EditorStarterGrant.MarkNewUnlock();
            TryDeliver();
        }

        private static void TryDeliver()
        {
            if (ApprenticeUnlocked) BraindanceSpecialization.DeliverApprenticeKit();
            EditorStarterGrant.TryDeliver(EditorUnlocked, log);
            CopyLicenseDocument.TryDeliver(CopyLicenseUnlocked);
        }

#if BRAINDANCE_QA
        internal static bool ReadyForQa => available;
#endif

        private static bool Register(Dictionary<string, NetworkUpgrade> upgrades,
            string id, int price, string title, string desc, string iconKey, Action onUnlock, string? prerequisite = null)
        {
            var definition = NetworkUpgrade.GetDefinition(id);
            if (definition != null && definition.source != ExpansionMod.Id) return false;
            if (EditorServiceRules.NeedsWildRegistration(definition != null, upgrades.ContainsKey(id)))
            {
                ModHelper.AddNetworkUpgrade(ExpansionMod.Id, id, price, EditingGroup,
                    () => ExpansionMod.L(title), () => id == ApprenticeId
                        ? ExpansionMod.L(desc, BraindanceSpecialization.TapeCount) : ExpansionMod.L(desc), onUnlock,
                    tab: BaseTab, iconKey: iconKey,
                    prerequisites: prerequisite == null ? Array.Empty<string>() : new[] { prerequisite },
                    subtitleLabel: GroupTitle, recommended: false);
                subscribed = true;
            }
            if (!RebindRuntimeDefinition(upgrades, id, iconKey)) return false;
            // Native GetPricePercent reads IsUnlocked() and counts distinct groups itself.
            if (SpecialistHelper.UpgradeGroups.TryAdd(id, EditingGroup)) linkedServices.Add(id);
            return true;
        }

        private static bool RebindRuntimeDefinition(Dictionary<string, NetworkUpgrade> upgrades,
            string id, string iconKey)
        {
            var definition = NetworkUpgrade.GetDefinition(id);
            if (definition == null || definition.source != ExpansionMod.Id ||
                !upgrades.TryGetValue(id, out var runtime) ||
                !string.IsNullOrEmpty(runtime.source) && runtime.source != ExpansionMod.Id) return false;

            // ES3 retains the bought/cooldown state, not the static mod definition or providers.
            // Preserve bought state, cooldown and funds. Refresh the price only on unbought rows.
            // Wild groups static definitions by (tab, subtitle). Replace only our own
            // old presentation, including tabs stored by 0.10.3, and attach the provider.
            definition.tab = BaseTab;
            definition.subtitle = EditingGroup;
            definition.subtitleProvider = GroupTitle;
            definition.recommended = false;
            definition.iconKey = iconKey;
            runtime.source = definition.source;
            runtime.titleProvider = definition.titleProvider;
            runtime.subtitle = definition.subtitle;
            runtime.subtitleProvider = definition.subtitleProvider;
            runtime.descriptionProvider = definition.descriptionProvider;
            runtime.alreadyBoughtProvider = definition.alreadyBoughtProvider;
            runtime.iconKey = definition.iconKey;
            runtime.tab = definition.tab;
            runtime.recommended = definition.recommended;
            if (!runtime.IsUnlocked()) runtime.cost = definition.cost;
#if BRAINDANCE_ACTORS
            // A saved pre-0.10.114 upper actor row must not require both careers.
            if (id == ActorAppointments.UpperId) runtime.prerequisite.Remove(EditorId);
#endif
            foreach (var required in definition.prerequisite)
                if (!runtime.prerequisite.Contains(required)) runtime.prerequisite.Add(required);
            return true;
        }
    }
}
