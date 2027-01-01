using System;
using System.Linq;
using System.Runtime.Serialization;
using System.Threading;

namespace SoloStone
{
    public enum LauncherPhase { Starting, Ready, Working, Launching, Running, Restarting, NotInstalled, Closing }
    public enum UpdateUi { Pending, NotConfigured, Off, Checking, UpToDate, Applying, Committing, Offered, Declined, NeedsConfirmation, Held, Failed, Skipped, Swapped }

    public interface ILauncherOps
    {
        IDisposable Lease(bool startup = false);                                             // the lifecycle lease
        ResumeOutcome Resume();
        bool FinishRestore();                                           // under the lifecycle lease
        bool AfterHelper { get; } // A helper opened this launcher, so its note is news, and the update it reports on must not start again here.
        StatusReport Status();                                           // reads only, no network
        UpdateStatus Check(CancellationToken cancel);                    // the only network use
        UpdateResult Apply(bool acceptWarning, CancellationToken cancel, string offeredVersion, Action committing, string source = null);
        UpdateResult ApplyLocalFile(string path, bool acceptWarning, CancellationToken cancel, Action committing, string source = null, string expectedVersion = null, string expectedPackageSha256 = null);
        void Restart();                                                  // start Root\app\SoloStone.exe again and exit this process
        int Launch(bool acceptWarning, Action<string> progress);         // no network from here on
        RollbackResult Rollback();
        RollbackResult ReturnToStable();
        RestoreResult RestoreBackup(string id, bool rollback, bool returnStable = false);
        BackupResult BackupSaves();                                             // an on-demand copy of the saves, read only
        BackupResult BackupSavesToFile(string path);                            // the portable .zip copy the player picks a place for
        RestoreResult RestoreSavesFromFile(string path);                        // restore from a portable .zip or a profile .xml
        DiagnosticLogExportResult ExportLogsToFile(string path);                // read-only diagnostic zip bundle
        void SaveUpdatesSetting(bool on);
        string SkippedVersion();                                         // the release the player chose to skip, or null
        void SkipVersion(string version);
        void RepairFirewall();
        void SetProtection(bool appContainer);
        ClientUpgradePlan PlanClientUpgrade(string source, string releaseVersion = null);
        ClientUpgradeResult UpgradeClient(string source, bool acceptWarning, bool allowNoRollback, Action<string> progress, CancellationToken cancel);
        long DeleteClientBackup();
    }

    // Pure launcher window state. The buttons ask this what they may do.
    public sealed class LauncherModel
    {
        public LauncherPhase Phase { get; private set; } = LauncherPhase.Starting;
        public UpdateUi Update { get; private set; } = UpdateUi.Pending;
        public string UpdateText { get; private set; } = "";
        public StatusReport Report { get; private set; }
        public string Notice { get; private set; } = "";
        public bool NoticeIsProblem { get; private set; }
        public bool WarningConfirmed { get; private set; }
        public string OfferedVersion { get; private set; }
        public UpdateResult PendingUpdate { get; private set; }
        public string PendingLocalFile { get; private set; }
        public string PendingLocalVersion { get; private set; }
        public string PendingLocalSha256 { get; private set; }
        public SaveBackupInfo RollbackBackup { get; private set; }
        public bool PendingReturnToStable { get; private set; }
        public bool OffersBackup => RollbackBackup != null;
        public string BackupId => RollbackBackup?.Id;
        public string RollbackRestoreWarning { get; private set; }
        public string RollbackRestoreConfirmation => RollbackBackup == null ? null :
            RollbackRestoreWarning + "\r\n\r\nBackup: " + Texts.BackupLabel(RollbackBackup) + "\r\n\r\n" + Texts.RestoreWarning
            + "\r\n\r\n" + (PendingReturnToStable && !string.IsNullOrEmpty(StableReturnVersion)
                ? "After restoring, SoloStone will return to " + StableReturnVersion + " and restart."
                : "After restoring, SoloStone will roll back and restart.");
        public string RestoreRecoveryProblem { get; private set; }
        public bool ShouldRetryStatus => Phase == LauncherPhase.Ready && (RestoreRecoveryProblem != null || Report?.Verdict?.RetryRunning == true);
        public bool FirewallProblem { get; private set; }
        public bool UpgradeOpen { get; private set; }
        public string UpgradeSource { get; private set; } = "";
        public string CoupledRelease { get; private set; }
        public bool UpgradeChecking { get; private set; }
        public ClientUpgradePlan UpgradePlan { get; private set; }
        public bool UpgradeWarningConfirmed { get; private set; }
        public bool RestartRequired { get; private set; }
        public bool PendingRestoreContinuation { get; private set; }
        public int ExitCode { get; private set; }

        public LauncherModel(bool warningPreAccepted = false) { WarningConfirmed = warningPreAccepted; }

        public bool Installed => Report != null && Report.Installed;
        public bool IsPlaytest => Installed && SemVer.IsPrerelease(Report?.ReleaseVersion);
        public VerdictKind? Kind => Installed && Report.Verdict != null ? (VerdictKind?)Report.Verdict.Kind : null;
        public bool UpdateBusy => Update == UpdateUi.Checking || Update == UpdateUi.Applying || Update == UpdateUi.Committing;
        public bool Idle => Phase == LauncherPhase.Ready && RestoreRecoveryProblem == null && !RestartRequired && !SwapInProgress;
        internal static bool NeedsRestart(StatusReport status) => status == null
            || (status.JournalActive && status.JournalPhase != SwapJournal.Swapped)
            || (!string.IsNullOrEmpty(status.JournalPhase) && status.JournalPhase != SwapJournal.Swapped);
        public bool SwapInProgress => Report != null && ((Report.JournalActive && Report.JournalPhase != SwapJournal.Swapped) || (!string.IsNullOrEmpty(Report.JournalPhase) && Report.JournalPhase != SwapJournal.Swapped));
        public bool HasClientBackup => Installed && !string.IsNullOrEmpty(Report.ClientBackupVersion);
        public string ClientBackupVersion => HasClientBackup ? Report.ClientBackupVersion : null;
        public long ClientBackupBytes => HasClientBackup ? Report.ClientBackupBytes : 0;
        public bool CanPlay => Idle && Installed && Report.ProtectionProblem == null && Kind != VerdictKind.Block && (Kind != VerdictKind.Warning || WarningConfirmed) && !UpdateBusy && !UpgradeOpen;
        public bool ShowWarning => Installed && Kind == VerdictKind.Warning;
        public bool CanConfirmWarning => ShowWarning && Idle;
        public bool CanSkip => Update == UpdateUi.Checking || Update == UpdateUi.Applying;
        public bool CanOffer => Idle && Update == UpdateUi.Offered;
        public bool CanSkipVersion => CanOffer && !string.IsNullOrEmpty(OfferedVersion);
        public bool CanConfirmUpdate => Idle && Update == UpdateUi.NeedsConfirmation && PendingUpdate != null;
        public string StableReturnVersion => Installed && !string.IsNullOrEmpty(Report.StableReturnVersion) ? Report.StableReturnVersion : null;
        public bool CanRollback => Idle && Installed && (!string.IsNullOrEmpty(Report.PreviousVersion) || Report.ClientBackupRestorable);
        public bool CanReturnToStable => Idle && Installed && !string.IsNullOrEmpty(StableReturnVersion) && !UpdateBusy && !UpgradeOpen;
        public bool ShowSeparateReturnToStable => !string.IsNullOrEmpty(StableReturnVersion) && StableReturnVersion != Report?.PreviousVersion;
        public bool RollbackTargetsStable => !string.IsNullOrEmpty(StableReturnVersion) && StableReturnVersion == Report?.PreviousVersion;
        public string RollbackButtonText => RollbackTargetsStable
            ? Texts.ReturnToStableText(StableReturnVersion)
            : !string.IsNullOrEmpty(Report?.PreviousVersion) ? Texts.RollBackToText(Report.PreviousVersion)
            : Report?.ClientBackupRestorable == true ? Texts.RollBackClientCopy
            : Texts.RollBack;
        public string RestoreBackupButtonText => PendingReturnToStable && !string.IsNullOrEmpty(StableReturnVersion)
            ? Texts.RestoreAndReturnText(StableReturnVersion)
            : !string.IsNullOrEmpty(Report?.PreviousVersion) ? Texts.RestoreAndRollBackText(Report.PreviousVersion)
            : Texts.RestoreBackup;
        public string RestoreBackupDialogTitle => PendingReturnToStable && !string.IsNullOrEmpty(StableReturnVersion)
            ? Texts.ReturnToStableText(StableReturnVersion)
            : Texts.RestoreBackup;
        public bool CanInstallFromFile => Idle && Installed && Report.UpdatesConfigured && !UpdateBusy && !UpgradeOpen;
        public bool CanRestoreBackup => Idle && OffersBackup;
        public bool CanBackupSaves => Idle && Installed;
        public bool HasSaveBackups => Installed && Report.Backups?.Length > 0;
        public bool CanRestoreSaves => CanBackupSaves;
        public bool CanExportLogs => Phase == LauncherPhase.Ready || Phase == LauncherPhase.NotInstalled;
        public bool CanDeploySteamDeck => Idle && Installed && !UpdateBusy && !UpgradeOpen;
        public bool CanUpgradeClient => Idle && Installed && !UpdateBusy;
        public bool CanDeleteClientBackup => Idle && HasClientBackup && !UpdateBusy;
        public bool CanRunClientUpgrade => Idle && UpgradeOpen && !UpgradeChecking && UpgradePlan != null && UpgradePlan.Ready
            && (!UpgradePlan.NeedsWarningConfirmation || UpgradeWarningConfirmed);
        public string UpgradeGoText => UpgradePlan?.SameBuild == true
            ? (UpgradePlan.Space == UpgradeSpaceKind.NoRollbackOnly ? "Recopy without rollback" : "Recopy same build…")
            : CoupledRelease != null ? "Update SoloStone and Hearthstone copy" : UpgradePlan?.Space == UpgradeSpaceKind.NoRollbackOnly ? Texts.UpgradeClientNoRollback : Texts.UpgradeClientGo;
        public string UpgradeStatusText {
            get {
                if (UpgradeChecking) return "Checking Hearthstone folder and disk space…";
                if (UpgradePlan == null) return CoupledRelease == null
                    ? "Update Hearthstone in Battle.net, quit Battle.net, then check your folder."
                    : "SoloStone " + CoupledRelease + " needs a new Hearthstone copy. Update Hearthstone in Battle.net, quit Battle.net, then check its folder.";
                if (UpgradePlan.Problem != null) return UpgradePlan.Problem;
                string found = UpgradePlan.SourceVerdict?.FoundVersion ?? "unknown";
                string lead = UpgradePlan.NeedsWarningConfirmation
                    ? UpgradePlan.SourceVerdict.Message + " "
                    : "Ready to update your offline copy to Hearthstone " + found + ". ";
                if (UpgradePlan.SameBuild)
                    lead = "Both copies use Hearthstone " + Texts.Version(found, UpgradePlan.SourceVerdict.FoundBuild)
                        + ". Update Hearthstone in Battle.net first for a newer version. Recopy only for repair or a language change. "
                        + (UpgradePlan.NeedsWarningConfirmation ? UpgradePlan.SourceVerdict.Message + " " : "");
                if (UpgradePlan.Space == UpgradeSpaceKind.NoRollbackOnly)
                    return lead + "Not enough free space to keep a rollback backup: free up " + ClientUpgrade.Gb(UpgradePlan.ExtraBytesForRollback)
                        + " and click Check again to keep rollback available, or choose \"" + UpgradeGoText + "\".";
                return lead + "Your current " + (UpgradePlan.CurrentClientVersion ?? "client") + " copy will be kept as a rollback backup. Saves stay untouched.";
            }
        }
        public bool CanSwitch => Idle && Installed && Report.UpdatesConfigured;
        public bool UpdatesOn => Installed && Report.CheckForUpdates && Report.UpdatesConfigured;
        public bool CanUninstall => Idle && Installed;
        public bool AppContainer => Report?.AppContainer == true;
        public bool CanChangeProtection => Idle && Installed && !UpgradeOpen && !UpdateBusy;
        public bool CanFixFirewall => CanChangeProtection && !AppContainer && (FirewallProblem || Report.ProtectionProblem != null);
        public bool CanClose => Phase != LauncherPhase.Launching && Phase != LauncherPhase.Working && Phase != LauncherPhase.Restarting && Update != UpdateUi.Applying;
        public string TestedLine => Texts.TestedLine(Texts.Version(Report?.Verdict?.TestedVersion ?? Report?.TestedVersion, Report?.Verdict?.TestedBuild));
        public string YourLine => Texts.YourLine(Texts.Version(Report?.Verdict?.FoundVersion ?? Report?.ClientVersion, Report?.Verdict?.FoundBuild));
        public string VersionLine => Texts.SoloStoneLine(Report?.ReleaseVersion);
        public string Headline => Kind == null ? (Installed ? "" : Texts.NotInstalled) : Texts.Headline(Report.Verdict);
        public string Detail => Texts.Detail(Report?.Verdict);

        public void BeginStart() { Phase = LauncherPhase.Starting; Update = UpdateUi.Pending; UpdateText = ""; }
        public void Resumed(ResumeOutcome outcome) {
            if (outcome == ResumeOutcome.Undone) Say("An update did not finish, so it was undone. Your earlier version is back.", true);
        }
        public void ApplyReport(StatusReport report) {
            Report = report;
            if (OffersBackup && report.RetainedBackupIds != null && !report.RetainedBackupIds.Contains(BackupId)) ClearRollbackBackup();
            if (report.RestoreRecovered) {
                RestoredDuringRecovery();
            } else if (report.RestoreRecoveryProblem != null) {
                RestoreRecoveryFailed(report.RestoreRecoveryProblem);
            } else if (RestoreRecoveryProblem != null) {
                if (Notice == RestoreRecoveryProblem) Say("", false);
                RestoreRecoveryProblem = null;
            }
            // The signed list can move a client between tiers, so a stale tick must not carry over.
            if (Kind != VerdictKind.Warning) WarningConfirmed = false;
        }
        // Once, at start: later status reads must not talk over what the player just did.
        public void ShowStartNote(StatusReport report) { if (!string.IsNullOrEmpty(report.UpdateNote)) Say(report.UpdateNote, true); }
        public void NotInstalled() { Phase = LauncherPhase.NotInstalled; }
        public void UpdateChecking() { Update = UpdateUi.Checking; UpdateText = "Checking for updates…"; }
        public void UpdateChecked(UpdateStatus status) {
            UpdateText = status.Message ?? "";
            switch (status.State) {
                case UpdateState.NotConfigured: Update = UpdateUi.NotConfigured; UpdateText = "Updates are not set up in this build."; break;
                case UpdateState.Off: Update = UpdateUi.Off; UpdateText = "Update checks are off."; break;
                case UpdateState.UpToDate: Update = UpdateUi.UpToDate; break;
                case UpdateState.Held: Update = UpdateUi.Held; break;
                case UpdateState.Failed: Update = UpdateUi.Failed; break;
                case UpdateState.Busy: Update = UpdateUi.Failed; break;
                default: Update = UpdateUi.Offered; OfferedVersion = status.Latest?.Version; break; // Available: the player chooses
            }
        }
        // The newest release is the one the player skipped: say so, offer nothing.
        public void UpdateVersionSkipped(string version) {
            Update = UpdateUi.Declined; OfferedVersion = null;
            UpdateText = "SoloStone " + version + " is available, but you skipped it.";
        }
        void ClearLocalOffer() { PendingLocalFile = null; PendingLocalVersion = null; PendingLocalSha256 = null; }
        public void UpdateLater() { Update = UpdateUi.Declined; OfferedVersion = null; ClearLocalOffer(); UpdateText = "No update this time. SoloStone will ask again next time."; }
        public void VersionSkipped(string version) { Notice = ""; NoticeIsProblem = false; Update = UpdateUi.Declined; OfferedVersion = null; ClearLocalOffer(); UpdateText = "Skipped SoloStone " + version + ". SoloStone will ask again when a newer version is out."; }
        public void UpdateApplying() { Notice = ""; NoticeIsProblem = false; Update = UpdateUi.Applying; UpdateText = "Downloading and checking the update…"; }
        public void UpdateApplyingLocal() { Notice = ""; NoticeIsProblem = false; Update = UpdateUi.Applying; UpdateText = "Checking your update file…"; }
        public void UpdateCommitting() { Update = UpdateUi.Committing; UpdateText = "Installing the update…"; }
        public void UpdateApplied(UpdateResult result, string localFile = null) {
            UpdateText = result.Message ?? "";
            switch (result.Outcome) {
                case UpdateOutcome.Swapped: Update = UpdateUi.Swapped; ClearLocalOffer(); UpdateText = result.Message; break;
                case UpdateOutcome.NeedsConfirmation:
                    Update = UpdateUi.NeedsConfirmation; PendingUpdate = result;
                    if (localFile != null) { PendingLocalFile = localFile; PendingLocalVersion = result.Version; PendingLocalSha256 = result.PackageSha256; }
                    else ClearLocalOffer();
                    break;
                case UpdateOutcome.NeedsClientUpgrade:
                    Update = UpdateUi.Offered; OfferedVersion = result.Version;
                    if (localFile != null) { PendingLocalFile = localFile; PendingLocalVersion = result.Version; PendingLocalSha256 = result.PackageSha256; }
                    else ClearLocalOffer();
                    OpenUpgradePanel();
                    CoupledRelease = result.Version;
                    break;
                case UpdateOutcome.Held: Update = UpdateUi.Held; ClearLocalOffer(); break;
                case UpdateOutcome.NewerOffered: Update = UpdateUi.Offered; OfferedVersion = result.Version; ClearLocalOffer(); break;
                case UpdateOutcome.Nothing: Update = UpdateUi.UpToDate; ClearLocalOffer(); break;
                default: Update = UpdateUi.Failed; ClearLocalOffer(); break;
            }
        }
        public void UpdateSkipped() { Update = UpdateUi.Skipped; ClearLocalOffer(); UpdateText = "Update skipped. You can play now. SoloStone will look again next time."; }
        public void UpdateFailed(string message) { Update = UpdateUi.Failed; ClearLocalOffer(); UpdateText = "The update did not install, so the current version stays. " + message; }
        public void Ready() { Phase = LauncherPhase.Ready; }
        internal void RefreshSaveBackups(SaveBackupInfo[] backups) { Report.Backups = backups.Select(backup => backup.Id).ToArray(); }
        public void Restarting() { Phase = LauncherPhase.Restarting; }
        public void ConfirmWarning(bool on) { WarningConfirmed = on && ShowWarning; }
        public void SwitchChanged(bool on) { if (Report != null) Report.CheckForUpdates = on; if (!on) { Update = UpdateUi.Off; UpdateText = "Update checks are off."; } }
        public void ClearUpdateOffer() { PendingUpdate = null; ClearLocalOffer(); }

        void Say(string text, bool problem) { Notice = text ?? ""; NoticeIsProblem = problem; }
        public void Busy(string text) { Phase = LauncherPhase.Working; Say(text, false); }
        public void LaunchStarted() { Phase = LauncherPhase.Launching; FirewallProblem = false; Say("Starting SoloStone…", false); }
        public void LaunchProgress(string message) {
            Say(message, false);
            if ((message ?? "").StartsWith("SoloStone is running", StringComparison.Ordinal)) Phase = LauncherPhase.Running;
        }
        public void LaunchEnded(int code, string error, bool repairRules = false) {
            if (error == null && code == 0) { Phase = LauncherPhase.Closing; ExitCode = 0; return; }
            Phase = LauncherPhase.Ready; ExitCode = 1;
            Say(error ?? "The game stopped. Your installation and saves were kept.", true);
            FirewallProblem = repairRules;
        }
        void Settle() { if (Phase == LauncherPhase.Working || Phase == LauncherPhase.Launching) Phase = LauncherPhase.Ready; }
        public void RolledBack(RollbackResult result) {
            ClearRollbackBackup();
            switch (result.Outcome) {
                case RollbackOutcome.Done: Say(result.Message, false); Phase = LauncherPhase.Restarting; break;
                case RollbackOutcome.SaveSchemaTooNew: Say(result.Message, true); RollbackBackup = result.Backup; RollbackRestoreWarning = result.Message; PendingReturnToStable = result.IsStableReturn; Settle(); break;
                default: Say(result.Message, true); Settle(); break;
            }
        }
        void ClearRollbackBackup() { RollbackBackup = null; RollbackRestoreWarning = null; PendingReturnToStable = false; }
        public void Restored(RestoreResult result) { PendingRestoreContinuation = false; Say(result.Message, false); ClearRollbackBackup(); Settle(); }
        public void LogsExported(DiagnosticLogExportResult result) {
            Say(result?.Message ?? "Diagnostic logs exported.", false);
            if (Phase == LauncherPhase.Working) Phase = Installed ? LauncherPhase.Ready : LauncherPhase.NotInstalled;
        }
        public void RequireRestart(string message) { PendingRestoreContinuation = false; ClearRollbackBackup(); RestartRequired = true; Phase = LauncherPhase.Ready; Say(message, true); }
        internal void MarkPendingRestoreContinuation() { PendingRestoreContinuation = true; }
        internal void RestoredDuringRecovery() {
            bool wasContinuation = PendingRestoreContinuation || OffersBackup;
            PendingRestoreContinuation = false;
            ClearRollbackBackup();
            RestoreRecoveryProblem = null;
            if (wasContinuation)
                Say("Your saves were restored, but switching versions did not finish. Try switching versions again.", true);
            else
                Say("Your saves were restored.", false);
            Settle();
        }
        internal void RestoreRecoveryFailed(string problem) { RestoreRecoveryProblem = problem; Say(problem, true); }
        public void SavesBackedUp(BackupResult result) { Say(result.Message, false); Settle(); }
        public void Failure(string message) { Say(message, true); Settle(); }
        public void Info(string message) { Say(message, false); }
        public void ProtectionChanged(bool appContainer) {
            Report.AppContainer = appContainer;
            Report.ProtectionProblem = null;
            FirewallProblem = false;
            Say(appContainer ? "AppContainer is ready. " + Texts.SandboxHelp : "Windows Firewall protection verified.", false);
            Settle();
        }
        public void FirewallRepaired() { Report.ProtectionProblem = null; FirewallProblem = false; Say("The internet block is in place again.", false); Settle(); }
        public void OpenUpgrade() {
            if (CanUpgradeClient) OpenUpgradePanel();
        }
        void OpenUpgradePanel() {
            UpgradeOpen = true;
            if (string.IsNullOrWhiteSpace(UpgradeSource)) UpgradeSource = Report?.ClientSourcePath ?? "";
            UpgradePlan = null; UpgradeWarningConfirmed = false;
        }
        public void CloseUpgrade() {
            if (!string.IsNullOrEmpty(PendingLocalFile)) {
                ClearLocalOffer();
                Update = UpdateUi.Declined;
                OfferedVersion = null;
                UpdateText = "No update this time. Choose the update file again when you are ready.";
            }
            UpgradeOpen = false; CoupledRelease = null; UpgradeChecking = false; UpgradePlan = null; UpgradeWarningConfirmed = false;
        }
        public void EditUpgradeSource(string source) { UpgradeSource = source ?? ""; UpgradePlan = null; UpgradeWarningConfirmed = false; }
        public void BeginUpgradeCheck(string source) { EditUpgradeSource(source); UpgradeChecking = true; }
        public void FinishUpgradeCheck(ClientUpgradePlan plan) { UpgradeChecking = false; UpgradePlan = plan; if (plan != null && !string.IsNullOrEmpty(plan.Source)) UpgradeSource = plan.Source; }
        public void ConfirmUpgradeWarning(bool on) { UpgradeWarningConfirmed = on && UpgradePlan != null && UpgradePlan.NeedsWarningConfirmation; }
        public void ClientUpgraded(ClientUpgradeResult result) {
            CloseUpgrade();
            Say("Client copy updated to Hearthstone " + result.Record.ClientVersion + (result.BackupCreated
                ? ". Previous " + result.PreviousVersion + " copy kept for rollback."
                : ". Saves were kept untouched."), false);
            Settle();
        }
        public void ClientBackupDeleted(long freed) {
            Say("Deleted previous client backup copy (freed " + ClientUpgrade.Gb(freed) + ").", false);
            Settle();
        }

        public LauncherSnapshot Snapshot() => new LauncherSnapshot {
            Window = "launcher", Phase = Phase.ToString(), Update = Update.ToString(), UpdateText = UpdateText, Installed = Installed, Verdict = Report?.Verdict?.KindName,
            TestedVersion = Report?.Verdict?.TestedVersion ?? Report?.TestedVersion, ClientVersion = Report?.Verdict?.FoundVersion ?? Report?.ClientVersion, ReleaseVersion = Report?.ReleaseVersion,
            PreviousVersion = Report?.PreviousVersion, StableReturnVersion = StableReturnVersion, HeldVersion = Report?.HeldVersion, HeldReason = Report?.HeldReason, UpdatesConfigured = Report?.UpdatesConfigured ?? false, CheckForUpdates = Report?.CheckForUpdates ?? false,
            Notice = Notice, NoticeIsProblem = NoticeIsProblem, WarningConfirmed = WarningConfirmed, CanPlay = CanPlay, CanSkip = CanSkip, CanConfirmUpdate = CanConfirmUpdate, CanInstallFromFile = CanInstallFromFile, CanUpdateNow = CanOffer, CanLater = CanOffer, CanSkipVersion = CanSkipVersion, OfferedVersion = OfferedVersion,
            CanRollback = CanRollback, CanReturnToStable = CanReturnToStable, CanRestoreBackup = CanRestoreBackup, CanBackupSaves = CanBackupSaves, CanRestoreSaves = CanRestoreSaves, CanDeploySteamDeck = CanDeploySteamDeck, CanSwitch = CanSwitch, CanUninstall = CanUninstall, CanFixFirewall = CanFixFirewall, AppContainer = AppContainer, CanChangeProtection = CanChangeProtection,
            CanUpgradeClient = CanUpgradeClient, CanDeleteClientBackup = CanDeleteClientBackup, ClientBackupVersion = ClientBackupVersion, ClientBackupBytes = ClientBackupBytes,
            UpgradeOpen = UpgradeOpen, UpgradeSpace = UpgradePlan?.Space.ToString(), CanRunClientUpgrade = CanRunClientUpgrade,
            Backups = Report?.Backups ?? new string[0], JournalPhase = Report?.JournalPhase };
    }

    [DataContract] public sealed class LauncherSnapshot
    {
        [DataMember(Name = "window")] public string Window;
        [DataMember(Name = "phase")] public string Phase;
        [DataMember(Name = "update")] public string Update;
        [DataMember(Name = "updateText")] public string UpdateText;
        [DataMember(Name = "installed")] public bool Installed;
        [DataMember(Name = "verdict")] public string Verdict;
        [DataMember(Name = "testedVersion")] public string TestedVersion;
        [DataMember(Name = "clientVersion")] public string ClientVersion;
        [DataMember(Name = "releaseVersion")] public string ReleaseVersion;
        [DataMember(Name = "previousVersion")] public string PreviousVersion;
        [DataMember(Name = "stableReturnVersion")] public string StableReturnVersion;
        [DataMember(Name = "heldVersion")] public string HeldVersion;
        [DataMember(Name = "heldReason")] public string HeldReason;
        [DataMember(Name = "updatesConfigured")] public bool UpdatesConfigured;
        [DataMember(Name = "checkForUpdates")] public bool CheckForUpdates;
        [DataMember(Name = "notice")] public string Notice;
        [DataMember(Name = "noticeIsProblem")] public bool NoticeIsProblem;
        [DataMember(Name = "warningConfirmed")] public bool WarningConfirmed;
        [DataMember(Name = "canPlay")] public bool CanPlay;
        [DataMember(Name = "canSkip")] public bool CanSkip;
        [DataMember(Name = "canConfirmUpdate")] public bool CanConfirmUpdate;
        [DataMember(Name = "canInstallFromFile")] public bool CanInstallFromFile;
        [DataMember(Name = "canUpdateNow")] public bool CanUpdateNow;
        [DataMember(Name = "canLater")] public bool CanLater;
        [DataMember(Name = "canSkipVersion")] public bool CanSkipVersion;
        [DataMember(Name = "offeredVersion")] public string OfferedVersion;
        [DataMember(Name = "canRollback")] public bool CanRollback;
        [DataMember(Name = "canReturnToStable")] public bool CanReturnToStable;
        [DataMember(Name = "canRestoreBackup")] public bool CanRestoreBackup;
        [DataMember(Name = "canBackupSaves")] public bool CanBackupSaves;
        [DataMember(Name = "canRestoreSaves")] public bool CanRestoreSaves;
        [DataMember(Name = "canDeploySteamDeck")] public bool CanDeploySteamDeck;
        [DataMember(Name = "canSwitch")] public bool CanSwitch;
        [DataMember(Name = "canUninstall")] public bool CanUninstall;
        [DataMember(Name = "appContainer")] public bool AppContainer;
        [DataMember(Name = "canChangeProtection")] public bool CanChangeProtection;
        [DataMember(Name = "canFixFirewall")] public bool CanFixFirewall;
        [DataMember(Name = "canUpgradeClient")] public bool CanUpgradeClient;
        [DataMember(Name = "canDeleteClientBackup")] public bool CanDeleteClientBackup;
        [DataMember(Name = "clientBackupVersion")] public string ClientBackupVersion;
        [DataMember(Name = "clientBackupBytes")] public long ClientBackupBytes;
        [DataMember(Name = "upgradeOpen")] public bool UpgradeOpen;
        [DataMember(Name = "upgradeSpace")] public string UpgradeSpace;
        [DataMember(Name = "canRunClientUpgrade")] public bool CanRunClientUpgrade;
        [DataMember(Name = "backups")] public string[] Backups;
        [DataMember(Name = "journalPhase")] public string JournalPhase;
        public string ToJson() => System.Text.Encoding.UTF8.GetString(JsonBytes.ToBytes(this));
    }

    // Resume and check at startup. Apply only after the player accepts an offer.
    public sealed class LauncherRunner
    {
        readonly LauncherModel model; readonly ILauncherOps ops; readonly Action<Action> post;
        public LauncherRunner(LauncherModel model, ILauncherOps ops, Action<Action> post) { this.model = model; this.ops = ops; this.post = post; }

        string RecoverSaves() => RecoverSaves(out _);
        string RecoverSaves(out bool completedRestore) {
            completedRestore = false;
            try { completedRestore = ops.FinishRestore(); return null; }
            catch (Exception e) when (Messages.Expected(e)) {
                return "Save restore recovery is blocked. " + Messages.Friendly(e);
            }
        }
        // True when a new release was swapped in: the process restarted from Root\app and this one must load nothing more.
        public bool Start(CancellationToken skip) {
            bool restart = false;
            using (ops.Lease(startup:true)) {
                post(model.BeginStart);
                try {
                    var resumed = ops.Resume(); post(() => model.Resumed(resumed));
                    if (resumed == ResumeOutcome.HandedOff) restart = true;
                    else {
                    var report = ReadStatus(); post(() => { model.ApplyReport(report); if (ops.AfterHelper) model.ShowStartNote(report); });
                    if (!report.Installed) { post(model.NotInstalled); return false; }
                        CheckForUpdate(skip);
                    }
                }
                catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
                if (!restart) {
                    try { var report = ReadStatus(); post(() => model.ApplyReport(report)); }
                    catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
                    post(model.Ready);
                }
            }
            if (restart) Restart();
            return restart;
        }
        StatusReport ReadStatus() {
            string problem = RecoverSaves(out bool recovered);
            try {
                var report = ops.Status();
                report.RestoreRecoveryProblem = problem;
                report.RestoreRecovered = recovered;
                return report;
            }
            catch {
                if (problem != null) post(() => model.RestoreRecoveryFailed(problem));
                else if (recovered) post(model.RestoredDuringRecovery);
                throw;
            }
        }
        public StatusReport RefreshStatus() {
            using (ops.Lease(startup:true)) return ReadStatus();
        }
        bool WasSkipped(string version) {
            string skipped = ops.SkippedVersion();
            return version != null && SemVer.Valid(skipped) && !SemVer.Newer(version, skipped);
        }
        void CheckForUpdate(CancellationToken cancel) {
            post(model.UpdateChecking);
            try {
                var status = ops.Check(cancel);
                if (status.State == UpdateState.Available && WasSkipped(status.Latest?.Version))
                    post(() => model.UpdateVersionSkipped(status.Latest.Version));
                else post(() => model.UpdateChecked(status));
            }
            catch (OperationCanceledException) { post(model.UpdateSkipped); }
            catch (Exception e) when (Messages.Expected(e)) {
                post(() => model.UpdateChecked(new UpdateStatus { State = UpdateState.Failed, Message = "Couldn't check for updates." }));
            }
        }
        // After the player confirmed a Warning verdict on the new release.
        public bool ConfirmUpdate(CancellationToken skip, Action committing = null)
            => !string.IsNullOrEmpty(model.PendingLocalFile)
                ? ApplyLocal(model.PendingLocalFile, true, skip, committing, model.PendingLocalVersion, model.PendingLocalSha256)
                : ApplyChosen(true, skip, model.PendingUpdate?.Version, committing);
        // After the player chose Update now. The warning path, if any, asks again on its own.
        public bool UpdateNow(CancellationToken skip, Action committing = null) => ApplyChosen(false, skip, model.OfferedVersion, committing);
        public bool InstallFromFile(string path, CancellationToken skip, Action committing = null) => ApplyLocal(path, false, skip, committing, null, null);
        bool ApplyLocal(string path, bool acceptWarning, CancellationToken skip, Action committing, string expectedVersion, string expectedSha256) {
            bool restart = false;
            using (ops.Lease()) {
                post(model.UpdateApplyingLocal);
                try {
                    string problem = RecoverSaves();
                    if (problem != null) post(() => { model.UpdateFailed(problem); model.RestoreRecoveryFailed(problem); });
                    else {
                        var result = ops.ApplyLocalFile(path, acceptWarning, skip, committing, expectedVersion: expectedVersion, expectedPackageSha256: expectedSha256);
                        post(() => model.UpdateApplied(result, path));
                        restart = result.Outcome == UpdateOutcome.Swapped;
                    }
                }
                catch (OperationCanceledException) { post(model.UpdateSkipped); }
                catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.UpdateFailed(message)); }
                if (!restart) { try { var report = ReadStatus(); post(() => model.ApplyReport(report)); } catch (Exception e) when (Messages.Expected(e)) { } post(model.Ready); }
            }
            if (restart) Restart();
            return restart;
        }
        bool ApplyChosen(bool acceptWarning, CancellationToken skip, string offered, Action committing) {
            bool restart = false;
            using (ops.Lease()) {
                post(model.UpdateApplying);
                try {
                    // A pending restore must finish before the client or release files move, or its staged trees are stranded.
                    string problem = RecoverSaves();
                    if (problem != null) post(() => { model.UpdateFailed(problem); model.RestoreRecoveryFailed(problem); });
                    else {
                    var result = ops.Apply(acceptWarning, skip, offered, committing);
                    if (result.Outcome == UpdateOutcome.NewerOffered && WasSkipped(result.Version))
                        post(() => model.UpdateVersionSkipped(result.Version));
                    else post(() => model.UpdateApplied(result));
                    restart = result.Outcome == UpdateOutcome.Swapped;
                    }
                }
                catch (OperationCanceledException) { post(model.UpdateSkipped); }
                catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.UpdateFailed(message)); }
                if (!restart) { try { var report = ReadStatus(); post(() => model.ApplyReport(report)); } catch (Exception e) when (Messages.Expected(e)) { } post(model.Ready); }
            }
            if (restart) Restart();
            return restart;
        }
        public void Later() { post(model.UpdateLater); }
        // Remembered on disk, so later starts leave this release alone. A newer one is still offered.
        public void SkipVersion() {
            string version = model.OfferedVersion;
            if (string.IsNullOrEmpty(version)) return;
            try {
                using (ops.Lease()) { ops.SkipVersion(version); }
                post(() => { model.VersionSkipped(version); model.Ready(); });
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
        }
        void Restart() {
            post(model.Restarting);
            try { ops.Restart(); }
            catch (Exception e) {
                string fail = Messages.Friendly(e);
                post(() => model.RequireRestart("Close and reopen SoloStone to finish. " + fail));
            }
        }

        // Network is finished by now: the window enables Play only after Start returned.
        public int Play(bool acceptWarning) {
            if (model.Phase != LauncherPhase.Ready) throw new InvalidOperationException("Wait until SoloStone finishes starting.");
            post(model.LaunchStarted);
            try {
                int code;
                using (ops.Lease()) {
                    string problem = RecoverSaves();
                    if (problem != null) {
                        post(() => { model.LaunchEnded(1, problem); model.RestoreRecoveryFailed(problem); });
                        return 1;
                    }
                    code = ops.Launch(acceptWarning, message => post(() => model.LaunchProgress(message)));
                }
                post(() => model.LaunchEnded(code, null));
                return code;
            }
            catch (UpdateRestoredException e) {
                // This process's files were just swapped back. Play must not stay enabled here.
                string message = e.Message;
                post(() => model.Info(message));
                Restart();
                return 1;
            }
            catch (Exception e) {
                string message = Messages.Friendly(e);
                StatusReport report = null;
                try { report = RefreshStatus(); } catch (Exception) { }
                post(() => { model.LaunchEnded(1, message, e is FirewallRulesException); if (report != null) model.ApplyReport(report); });
                return 1;
            }
        }
        public void RollBack() => RunRollbackOrReturn(ops.Rollback);
        public void ReturnToStable() => RunRollbackOrReturn(ops.ReturnToStable);
        void RunRollbackOrReturn(Func<RollbackResult> action) {
            bool restart = false;
            try {
                using (ops.Lease()) {
                    // Rollback swaps release files, so a pending restore must finish first.
                    string problem = RecoverSaves();
                    if (problem != null) {
                        StatusReport report = null;
                        try { report = ops.Status(); if (report != null) report.RestoreRecoveryProblem = problem; } catch (Exception) { }
                        post(() => { if (report != null) model.ApplyReport(report); model.Failure(problem); model.RestoreRecoveryFailed(problem); });
                        return;
                    }
                    restart = ExecuteVersionSwitch(action, null);
                }
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
            if (restart) Restart();
        }
        bool ExecuteVersionSwitch(Func<RollbackResult> action, RestoreResult restored) {
            string prefix = restored == null ? "" : restored.Message + " ";
            RollbackResult result;
            try { result = action(); }
            catch (Exception e) {
                string fail = Messages.Friendly(e);
                StatusReport status = null;
                try { status = ReadStatus(); } catch (Exception) { }
                bool needsRestart = LauncherModel.NeedsRestart(status);
                post(() => {
                    if (restored != null) model.Restored(restored);
                    if (status != null) model.ApplyReport(status);
                    if (needsRestart) model.RequireRestart(prefix + "Switching versions could not finish. Close and reopen SoloStone to finish recovery. " + fail);
                    else model.Failure(prefix + "Switching versions did not finish: " + fail);
                });
                return false;
            }
            if (result.Outcome == RollbackOutcome.Done) {
                post(() => { if (restored != null) model.Restored(restored); model.RolledBack(result); });
                return true;
            }
            StatusReport after = null;
            try { after = ReadStatus(); } catch (Exception) { }
            bool needsRestartAfter = LauncherModel.NeedsRestart(after);
            post(() => {
                if (restored != null) model.Restored(restored);
                if (after != null) model.ApplyReport(after);
                if (needsRestartAfter)
                    model.RequireRestart(prefix + "Switching versions could not finish. Close and reopen SoloStone to finish recovery. " + result.Message);
                else if (restored != null && result.Outcome != RollbackOutcome.SaveSchemaTooNew)
                    model.Failure(prefix + "Switching versions did not finish: " + result.Message);
                else model.RolledBack(result);
            });
            return false;
        }
        public void RestoreBackup(string id, bool rollback = false, bool returnStable = false)
            => RunSaveOperation(() => ops.RestoreBackup(id, rollback, returnStable), model.Restored);
        public void RestoreBackupAndContinue(string id, bool returnStable) {
            bool restart = false;
            try {
                using (ops.Lease()) {
                    RestoreResult restored;
                    try { restored = ops.RestoreBackup(id, rollback: !returnStable, returnStable: returnStable); }
                    catch (Exception e) when (Messages.Expected(e)) {
                        string fail = Messages.Friendly(e);
                        string recAfterFail = RecoverSaves(out bool recovered);
                        StatusReport status = null;
                        try { status = ops.Status(); if (status != null) status.RestoreRecoveryProblem = recAfterFail; } catch (Exception) { }
                        if (recAfterFail != null) {
                            post(() => { if (status != null) model.ApplyReport(status); model.MarkPendingRestoreContinuation(); model.RestoreRecoveryFailed(recAfterFail); model.Failure(recAfterFail); });
                        } else if (recovered) {
                            var done = new RestoreResult { BackupId = id, Message = "Your saves were restored." };
                            post(() => { model.Restored(done); if (status != null) model.ApplyReport(status); model.Failure(done.Message + " Switching versions did not finish: " + fail); });
                        } else {
                            post(() => { model.Failure(fail); if (status != null) model.ApplyReport(status); });
                        }
                        return;
                    }
                    string rec = RecoverSaves();
                    if (rec != null) {
                        StatusReport status = null;
                        try { status = ops.Status(); if (status != null) status.RestoreRecoveryProblem = rec; } catch (Exception) { }
                        post(() => {
                            model.Restored(restored);
                            if (status != null) model.ApplyReport(status);
                            model.MarkPendingRestoreContinuation();
                            model.RestoreRecoveryFailed(rec);
                            model.Failure(restored.Message + " Switching versions did not finish: " + rec);
                        });
                        return;
                    }
                    restart = ExecuteVersionSwitch(returnStable ? ops.ReturnToStable : ops.Rollback, restored);
                }
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
            if (restart) Restart();
        }
        public void BackupSaves() => RunSaveOperation(ops.BackupSaves, model.SavesBackedUp);
        public void BackupSavesToFile(string path) => RunSaveOperation(() => ops.BackupSavesToFile(path), model.SavesBackedUp);
        public void RestoreSavesFromFile(string path) => RunSaveOperation(() => ops.RestoreSavesFromFile(path), model.Restored);
        public void ExportLogsToFile(string path) {
            DiagnosticLogExportResult result = null;
            string problem = null;
            try { result = ops.ExportLogsToFile(path); }
            catch (Exception e) { problem = Messages.Friendly(e); }
            post(() => {
                if (result != null) model.LogsExported(result);
                else {
                    bool wasInstalled = model.Installed;
                    model.Failure(problem);
                    if (!wasInstalled) model.NotInstalled();
                }
            });
        }

        void RunSaveOperation<T>(Func<T> operation, Action<T> success) where T : class {
            T result = null;
            StatusReport report = null;
            string problem = null;
            try {
                using (ops.Lease()) {
                    try { result = operation(); }
                    catch (Exception e) when (Messages.Expected(e)) { problem = Messages.Friendly(e); }
                    report = ReadStatus();
                }
            }
            catch (Exception e) when (Messages.Expected(e)) { if (problem == null) problem = Messages.Friendly(e); }
            post(() => {
                if (result != null) success(result);
                if (problem != null) model.Failure(report == null ? model.RestoreRecoveryProblem ?? problem : problem);
                if (report != null) model.ApplyReport(report);
            });
        }
        public void SetUpdates(bool on) {
            try {
                using (ops.Lease()) { ops.SaveUpdatesSetting(on); }
                post(() => model.SwitchChanged(on));
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
        }
        public void SetProtection(bool appContainer) {
            try {
                using (ops.Lease()) { ops.SetProtection(appContainer); }
                post(() => model.ProtectionChanged(appContainer));
            }
            catch (Exception e) {
                string message = e is FirewallCancelledException && model.AppContainer
                    ? "Firewall permission was cancelled. AppContainer is still selected." : Messages.Friendly(e);
                post(() => model.Failure(message));
            }
        }
        public void RepairFirewall() {
            try {
                using (ops.Lease()) { ops.RepairFirewall(); }
                post(model.FirewallRepaired);
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
        }
        public void CheckClientUpgrade(string source) {
            post(() => model.BeginUpgradeCheck(source));
            try {
                var plan = ops.PlanClientUpgrade(source, model.CoupledRelease);
                post(() => model.FinishUpgradeCheck(plan));
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.FinishUpgradeCheck(new ClientUpgradePlan { Source = source ?? "", Problem = message })); }
        }
        public void UpgradeClient(string source, bool acceptWarning, bool allowNoRollback, CancellationToken cancel) {
            string release = model.CoupledRelease;
            if (release != null) {
                UpgradeClientAndRelease(source, acceptWarning, cancel, release);
                return;
            }
            try {
                ClientUpgradeResult result;
                using (ops.Lease()) {
                    // The client copy is replaced, so a pending restore must finish first.
                    string problem = RecoverSaves();
                    if (problem != null) { post(() => { model.Failure(problem); model.RestoreRecoveryFailed(problem); }); return; }
                    result = ops.UpgradeClient(source, acceptWarning, allowNoRollback, message => post(() => model.Busy(message)), cancel);
                }
                var report = RefreshStatus();
                post(() => { model.ApplyReport(report); model.ClientUpgraded(result); });
            }
            catch (OperationCanceledException) { post(() => { model.Failure("Client upgrade was cancelled. Your installation and saves were kept."); }); }
            catch (Exception e) when (Messages.Expected(e)) {
                string message = Messages.Friendly(e);
                try { var report = RefreshStatus(); post(() => { model.Failure(message); model.ApplyReport(report); }); }
                catch (Exception) { post(() => model.Failure(message)); }
            }
        }
        void UpgradeClientAndRelease(string source, bool acceptWarning, CancellationToken cancel, string release) {
            try {
                UpdateResult result;
                using (ops.Lease()) {
                    // A pending restore must finish before client and release files move together.
                    string problem = RecoverSaves();
                    if (problem != null) { post(() => { model.Failure(problem); model.RestoreRecoveryFailed(problem); }); return; }
                    string localFile = model.PendingLocalFile;
                    result = !string.IsNullOrEmpty(localFile)
                        ? ops.ApplyLocalFile(localFile, acceptWarning, cancel, null, source, model.PendingLocalVersion, model.PendingLocalSha256)
                        : ops.Apply(acceptWarning, cancel, release, null, source);
                }
                if (result.Outcome == UpdateOutcome.Swapped) Restart();
                else if (result.Outcome == UpdateOutcome.NewerOffered)
                    post(() => { model.CloseUpgrade(); model.UpdateApplied(result); model.Ready(); });
                else post(() => model.Failure(result.Message));
            }
            catch (OperationCanceledException) { post(() => model.Failure("Client and SoloStone update cancelled.")); }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
        }
        public void DeleteClientBackup() {
            try {
                long freed;
                using (ops.Lease()) {
                    // Deleting the client backup removes the only other copy of the old client, so finish any pending restore first.
                    string problem = RecoverSaves();
                    if (problem != null) { post(() => { model.Failure(problem); model.RestoreRecoveryFailed(problem); }); return; }
                    freed = ops.DeleteClientBackup();
                }
                var report = RefreshStatus();
                post(() => { model.ApplyReport(report); model.ClientBackupDeleted(freed); });
            }
            catch (Exception e) when (Messages.Expected(e)) { string message = Messages.Friendly(e); post(() => model.Failure(message)); }
        }
    }
}
