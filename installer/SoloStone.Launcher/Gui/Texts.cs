using System;
using System.IO;
using System.Linq;

namespace SoloStone
{
    // Everything a player reads. No WinForms here, so the wording is tested on any machine.
    public enum VerdictTone { Neutral, Warning, Block }
    public static class Texts
    {
        public const string AppName = "SoloStone";
        public const string HowTitle = "How SoloStone works";
        public const string HowBody = "• Plays Hearthstone offline, on your PC.\r\n• Makes a separate copy of your Hearthstone. Your own install is only read, never changed.\r\n• Blocks the copy from the internet.";
        public const string BeforeBody = "• Hearthstone is installed through Battle.net.\r\n• Battle.net and Hearthstone are closed.\r\n• Choose Windows Firewall or AppContainer (Beta) before installing.";
        public const string LegalLine = "Includes no Hearthstone program files, art or sound. Card names and text belong to Blizzard (see NOTICE).";
        public const string FanNotice = "Unofficial fan project, not affiliated with Blizzard. Offline only; use at your own risk.";
        public const string ProjectUrl = "https://github.com/KeyStarr/SoloStone";
        public const string ProjectLinkText = "GitHub";
        public const string FreeNoticePrefix = "SoloStone is a free, community-driven project (";
        public const string FreeNoticeSuffix = "). It will never cost money or ask for payment — if someone sold this to you, you were scammed.";
        public const string FreeNotice = FreeNoticePrefix + ProjectLinkText + FreeNoticeSuffix;
        internal const string FreeNoticeWithUrl = FreeNoticePrefix + ProjectUrl + FreeNoticeSuffix;
        public const string FolderTitle = "Your Hearthstone folder";
        public const string FolderHint = "Not sure where it is? In Battle.net, open Hearthstone, click the gear next to Play, then Show in Explorer.";
        public const string FolderHelp = "Choose the folder where Hearthstone is installed. SoloStone only reads it.";
        public const string FolderBrowse = "Browse…";
        public const string Recheck = "Check again";
        public const string FolderNone = "No Hearthstone folder was found. Choose it with Browse.";
        public const string FolderChecking = "Checking this folder…";
        public const string AcceptWarning = "I understand. Continue with this client anyway.";
        public const string CopyTitle = "Where to put the offline copy";
        public const string CopyHelp = "The copy takes a lot of space. It must be a new or empty folder, outside your Hearthstone folder.";
        public const string ReviewTitle = "What will happen";
        public const string ReviewUpdates = "Check for updates when SoloStone starts";
        public const string ReviewUpdatesOff = "Updates are not set up in this build, so there is nothing to check.";
        public const string RunTitle = "Setting up SoloStone";
        public const string Install = "Install";
        public const string Next = "Next";
        public const string Back = "Back";
        public const string Cancel = "Cancel";
        public const string Close = "Close";
        public const string Retry = "Try again";
        public const string AskAgain = "Ask again";
        public const string RemovePartial = "Remove partial copy";
        public const string OpenLog = "Open log";
        public const string OpenSoloStone = "Open SoloStone";
        public const string Play = "Play";
        public const string Skip = "Skip update";
        public const string UpdateNow = "Update now";
        public const string Later = "Later";
        public const string SkipVersion = "Skip this version";
        public const string InstallUpdate = "Install this update";
        public const string InstallFromFile = "Install update from file…";
        public const string InstallFileFilter = "SoloStone update (*.ssupdate)|*.ssupdate";
        public const string InstallFileTitle = "Choose a SoloStone update file";
        public const string RollBack = "Roll back";
        public const string RollBackClientCopy = "Roll back Hearthstone copy";
        public static string RollBackToText(string version) => "Roll back to " + version;
        public static string ReturnToStableText(string version) => "Return to " + version;
        public static string RestoreAndReturnText(string version) => "Restore old saves & return to " + version;
        public static string RestoreAndRollBackText(string version) => "Restore old saves & roll back to " + version;
        public const string PlaytestBadge = "Early playtest";
        public const string BackUpSaves = "Back up saves…";
        public const string RestoreSaves = "Restore saves from file…";
        public const string ExportLogs = "Export logs…";
        public const string ExportLogsTitle = "Export diagnostic logs";
        public static string DefaultLogsFileName() => "SoloStone-logs-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".zip";
        public const string SteamDeck = "Steam Deck…";
        public const string SteamDeckTitle = "Steam Deck Setup & Updates";
        public const string SteamDeckTabSsh = "Over Wi-Fi (Easy Updates)";
        public const string SteamDeckTabExport = "USB Drive / LocalSend (No Terminal)";
        public const string SteamDeckIncludeSaves = "Replace Deck saves and settings with mine (backs up current Deck saves first)";
        public const string SteamDeckSavesNote = "Your current Deck progress is backed up first. Progress from both devices cannot be combined.";
        public const string SteamDeckEnableSshCommand = "sudo systemctl enable --now sshd";
        public const string SteamDeckPasswordNote = "Already set a Desktop Mode password? Skip running passwd. Nothing appears while typing. When asked for your password again, enter the same one.";
        public const string SteamDeckSshHint = "One-time setup on your Steam Deck:\r\n1. Hold Power -> Switch to Desktop.\r\n2. Open the applications menu and search for Konsole (press STEAM + X for the keyboard).\r\n3. If you have not set a Desktop Mode password yet, type: passwd\r\n4. To allow Wi-Fi updates, type: sudo systemctl enable --now sshd\r\n5. Keep both devices awake and plugged in. If Wi-Fi drops, reconnect and try again.";
        public const string SteamDeckSshDefaultsNote = "Default Deck address: steamdeck.local (or check STEAM -> Settings -> Internet -> your Wi-Fi -> IP Address).";
        public const string SteamDeckExportHint = "Creates a self-contained SoloStone-SteamDeck folder for a USB drive / microSD card (~14 GB total) or LocalSend (~27 GB free on Deck during first install).\r\nIn Desktop Mode on your Deck, open the folder in Dolphin and double-click \"Install SoloStone on Steam Deck.desktop\".\r\nIf KDE asks, click \"Execute\" or \"Allow Executing\". If it opens as text, right-click empty space -> Open Terminal Here, and run: bash install-on-deck.sh";
        public const string SteamDeckControllerTip = "In Gaming Mode: open SoloStone -> Controller icon -> Current Layout -> Templates -> \"Mouse Only\". Right trackpad moves the mouse, R2 clicks, L2 right-clicks. Leave Steam's Compatibility / Force Proton setting unchanged.";
        public const string SteamDeckShortcutMissing = "Installed — Steam shortcut still needed. In Desktop Mode on your Deck, open Steam -> Games -> Add a Non-Steam Game -> Browse, and select ~/Games/SoloStone/launcher/solostone.";
        public const string SteamDeckHostKeyHelp = "This check confirms you are connecting to your own Steam Deck.";
        public const string RestoreSavesTitle = "Restore saves";
        public const string RestoreBackup = "Restore backup";
        public const string ChooseSaveBackup = "Choose a save backup to restore.";
        public const string RestoreWarning = "Restoring this backup will replace your current saves and SoloStone settings. SoloStone will keep the replaced saves and settings in a separate folder next to the backups.";
        public const string NoSaveBackups = "There is no verified backup to restore.";
        public const string RestoringSaves = "Restoring your saves…";
        public const string RestoreProfileWarning = "Restoring this profile will replace your current saves. SoloStone will keep your replaced saves in a separate folder next to the backups.";
        public static string RestoreFileWarning(string path) => string.Equals(Path.GetExtension(path), ".xml", StringComparison.OrdinalIgnoreCase) ? RestoreProfileWarning : RestoreWarning;
        public static string DefaultBackupFileName() => "SoloStone-saves-" + DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + ".zip";
        public static string BackupLabel(SaveBackupInfo backup) {
            DateTime when;
            string time = DateTime.TryParse(backup.Utc, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out when)
                ? when.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC" : backup.Id;
            return time + (string.IsNullOrEmpty(backup.From) ? "" : ", SoloStone " + backup.From);
        }
        public const string UpgradeClient = "Update Hearthstone copy…";
        public const string UpgradeClientGo = "Update Hearthstone copy";
        public const string UpgradeClientNoRollback = "Upgrade without rollback";
        public const string DeleteClientBackup = "Delete backup copy";
        public static string DeleteClientBackupText(long bytes) => bytes > 0 ? DeleteClientBackup + " (frees ~" + ClientUpgrade.Gb(bytes) + ")" : DeleteClientBackup;
        public const string Uninstall = "Uninstall…";
        public const string FixFirewall = "Repair firewall";
        public const string Firewall = "Windows Firewall (recommended)";
        public const string AppContainer = "AppContainer (Beta)";
        public const string UseSandbox = "Use AppContainer (Beta)";
        public const string UseFirewall = "Use Windows Firewall";
        public const string ProtectionHelp = "Windows Firewall needs administrator approval and protects the copy even if opened directly. AppContainer needs no admin prompt and only protects games started through SoloStone.";
        public const string SandboxHelp = "Opening Hearthstone.exe directly skips AppContainer. Existing firewall rules stay in place.";
        public const string UpdatesSwitch = "Check for updates";
        public const string PlayWarning = "I understand. Play with this client anyway.";
        public const string UninstallAsk = "Remove SoloStone and its copy of Hearthstone? Your own Hearthstone is not touched. Saves are kept unless you choose to delete them.";
        // SoloStone records only the files it must check, not all 12 GB, so it can't tell what a player added to the copy.
        public static string UninstallAskFor(string client) => UninstallAsk + (string.IsNullOrEmpty(client) ? "" : " Everything in " + client + " is deleted, including anything you added there. Move your own files out first.");
        public const string UninstallSaves = "Also delete my saves. This cannot be undone.";
        public const string UninstallGo = "Uninstall";
        public const string UninstallKeep = "Keep SoloStone";
        public const string NotInstalled = "SoloStone is not set up yet.";

        public static string ReviewBody(string source, string target, bool updatesConfigured) =>
            "• Copy and check Hearthstone from " + source + " to " + target + ".\r\n"
            + "• Add offline files and give the copy separate Windows settings.\r\n"
            + (updatesConfigured ? "• If enabled, check GitHub for signed updates at launch. GitHub sees your internet address; SoloStone sends nothing else about you.\r\n" : "")
            + "Your Hearthstone folder, Battle.net and account stay unchanged. Your saves are kept when you uninstall.";
        public static string TestedLine(string tested) => "Latest client we tested with: " + (string.IsNullOrEmpty(tested) ? "unknown" : tested);
        public static string YourLine(string found) => "Your client: " + (string.IsNullOrEmpty(found) ? "unknown" : found);
        public static string SoloStoneLine(string release) => "SoloStone: " + (string.IsNullOrEmpty(release) ? "unknown" : release + (SemVer.IsPrerelease(release) ? " (" + PlaytestBadge + ")" : ""));
        public static string SpaceLine(long required, long free) =>
            "About " + Gb(required) + " needed. " + Gb(Math.Max(0, free)) + " available on that drive.";
        static string Gb(long bytes) => (bytes / (1024.0 * 1024 * 1024)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " GB";
        public static string Version(string version, string build) => string.IsNullOrEmpty(version) || string.IsNullOrEmpty(build) ? version : (build.IndexOf('.') >= 0 ? build : version + "." + build);
        public static VerdictTone VerdictColor(VerdictKind? kind) => kind == VerdictKind.Block ? VerdictTone.Block : kind == VerdictKind.Warning ? VerdictTone.Warning : VerdictTone.Neutral;
        public static string Headline(Verdict v) => v.Kind == VerdictKind.Allow ? "This client works with SoloStone."
            : v.Kind == VerdictKind.Warning ? "SoloStone has not been tested with this Hearthstone version."
            : v.Reasons != null && v.Reasons.Length != 0 ? (v.Reasons[0].StartsWith("This SoloStone release runs on Hearthstone ", StringComparison.Ordinal) ? "Client version " + Version(v.FoundVersion, v.FoundBuild) + " is not supported. Tested version: " + Version(v.TestedVersion, v.TestedBuild) + "." : string.Join(" ", v.Reasons)) : "SoloStone cannot use this client.";
        public static string Detail(Verdict v) {
            if (v == null) return "";
            if (v.Kind == VerdictKind.Block) return "";
            string lead = ClientPolicy.Sentence(Version(v.TestedVersion, v.TestedBuild), Version(v.FoundVersion, v.FoundBuild));
            string message = v.Message ?? "";
            string detail = message.StartsWith(lead, StringComparison.Ordinal) ? message.Substring(lead.Length).Trim() : message;
            if (v.Kind == VerdictKind.Block && v.Reasons != null) foreach (string reason in v.Reasons) detail = detail.Replace(reason, "").Trim();
            if (v.Kind == VerdictKind.Allow && !string.IsNullOrEmpty(v.FoundBuild) && !string.IsNullOrEmpty(v.TestedBuild) && v.FoundBuild.Split('.').Last() != v.TestedBuild.Split('.').Last()) detail = (detail + " Your build differs from the tested build.").Trim();
            return detail;
        }
        public static string LogFile(string root) => Path.Combine(root, "reports", "installer.log");
    }
}
