using System;
using System.IO;
using System.Linq;
using SoloStone;

static partial class Program
{
    static void LoaderHygieneTests(string temp)
    {
        string root = Path.Combine(temp, "loader-hygiene");
        Directory.CreateDirectory(root);

        // 1. Cache cleanup preserves SoloStoneBoardArt and removes stale loader cache entries (files + dirs).
        string client = Path.Combine(root, "cache-client");
        string cacheDir = Path.Combine(client, "BepInEx", "cache");
        string boardArtDir = Path.Combine(cacheDir, "SoloStoneBoardArt");
        string harmonyDir = Path.Combine(cacheDir, "harmony_cache");
        Directory.CreateDirectory(boardArtDir);
        Directory.CreateDirectory(harmonyDir);
        File.WriteAllText(Path.Combine(boardArtDir, "board_1.png"), "plate");
        File.WriteAllText(Path.Combine(harmonyDir, "patch.bin"), "stale");
        File.WriteAllText(Path.Combine(cacheDir, "chainloader_typeloader.dat"), "stale-types");
        File.SetAttributes(Path.Combine(cacheDir, "chainloader_typeloader.dat"), FileAttributes.ReadOnly);
        string logRoot = Path.Combine(root, "cache-log-root");
        int removed = LoaderHygiene.ClearLoaderCache(client, logRoot);
        Check(removed == 2, "cache cleanup removes stale file and directory");
        Check(Directory.Exists(boardArtDir) && File.ReadAllText(Path.Combine(boardArtDir, "board_1.png")) == "plate",
            "cache cleanup preserves SoloStoneBoardArt app data");
        Check(!Directory.Exists(harmonyDir) && !File.Exists(Path.Combine(cacheDir, "chainloader_typeloader.dat")),
            "cache cleanup deletes stale loader cache dir and read-only file");
        Check(File.Exists(InstallerLog.PathOf(logRoot)) && File.ReadAllText(InstallerLog.PathOf(logRoot)).Contains("Cleared 2 stale loader cache entries"),
            "cache cleanup records summary to installer.log");
        Check(LoaderHygiene.ClearLoaderCache(Path.Combine(root, "missing-client")) == 0,
            "cache cleanup handles missing client/cache gracefully");

        // Symlink inside BepInEx/cache is skipped without deleting target or throwing.
        string victimFile = Path.Combine(root, "victim.txt");
        File.WriteAllText(victimFile, "keep");
        string cacheLink = Path.Combine(cacheDir, "linked-cache.dat");
        if (LinkFile(cacheLink, victimFile, "cache cleanup skips symlinked entry"))
        {
            LoaderHygiene.ClearLoaderCache(client, logRoot);
            Check(File.Exists(victimFile) && File.ReadAllText(victimFile) == "keep",
                "cache cleanup never deletes through symlinked cache entry");
            File.Delete(cacheLink);
        }

        // 2. Stray loader detection.
        string strayClient = Path.Combine(root, "stray-client");
        foreach (string rel in CorePayload) WriteRel(strayClient, rel, "expected");
        WriteRel(strayClient, ".doorstop_version", "4.5.0");
        var expectedWithVersion = CorePayload.Concat(new[] { ".doorstop_version" }).ToArray();
        Check(LoaderHygiene.FindStrayFiles(strayClient, expectedWithVersion).Length == 0,
            "clean client with expected .doorstop_version has no stray files");

        // Custom plugins are allowed and ignored.
        WriteRel(strayClient, "BepInEx/plugins/Custom/MyMod.dll", "user mod");
        Check(LoaderHygiene.FindStrayFiles(strayClient, expectedWithVersion).Length == 0,
            "plugins under BepInEx/plugins/Custom are not flagged as stray");

        // Unexpected files in core, unstripped_corlib, plugins (outside Custom), patchers, and root proxy DLLs are flagged.
        WriteRel(strayClient, "BepInEx/core/OldHarmony.dll", "stray");
        WriteRel(strayClient, "BepInEx/unstripped_corlib/ExtraLib.dll", "stray");
        WriteRel(strayClient, "BepInEx/plugins/OldPlugin.dll", "stray");
        WriteRel(strayClient, "BepInEx/patchers/OldPatcher.dll", "stray");
        WriteRel(strayClient, "version.dll", "proxy");
        WriteRel(strayClient, "winmm.dll", "proxy");
        WriteRel(strayClient, "dwmapi.dll", "proxy");
        string[] stray = LoaderHygiene.FindStrayFiles(strayClient, CorePayload);
        Check(stray.Contains("BepInEx/core/OldHarmony.dll"), "flags stray file in BepInEx/core");
        Check(stray.Contains("BepInEx/unstripped_corlib/ExtraLib.dll"), "flags stray file in BepInEx/unstripped_corlib");
        Check(stray.Contains("BepInEx/plugins/OldPlugin.dll"), "flags stray file in BepInEx/plugins outside Custom");
        Check(stray.Contains("BepInEx/patchers/OldPatcher.dll"), "flags stray file in BepInEx/patchers");
        Check(stray.Contains("version.dll") && stray.Contains("winmm.dll") && stray.Contains("dwmapi.dll"),
            "flags stray root proxy DLLs");
        Check(stray.Contains(".doorstop_version"),
            "flags .doorstop_version when not in expected payload");
        Check(!stray.Any(s => s.Contains("Custom")), "never flags files inside Custom plugins");

        string strayLogRoot = Path.Combine(root, "stray-log-root");
        string warned = null;
        LoaderHygiene.WarnStrayFiles(strayClient, CorePayload, strayLogRoot, m => warned = m);
        Check(warned != null && warned.Contains("Unexpected loader files found") && File.ReadAllText(InstallerLog.PathOf(strayLogRoot)).Contains("OldHarmony.dll"),
            "WarnStrayFiles logs to installer.log and invokes progress warning");

        // 3. NoConfirm diagnostic formatting.
        DateTime launched = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        string diagClient = Path.Combine(root, "diag-client");
        WriteRel(diagClient, "winhttp.dll", "doorstop");
        WriteRel(diagClient, "BepInEx/plugins/SoloStone.Plugin.dll", "plugin");
        WriteRel(diagClient, "BepInEx/core/BepInEx.dll", "core");
        WriteRel(diagClient, "BepInEx/patchers/Extra.dll", "patcher");
        WriteRel(diagClient, "BepInEx/cache/chainloader.dat", "cache");
        WriteRel(diagClient, "winmm.dll", "stray-proxy");
        string diagLog = Path.Combine(diagClient, "BepInEx", "LogOutput.log");
        File.WriteAllText(diagLog, "Info: boot\nError: loader boom\nInfo: exiting\n");
        File.SetLastWriteTimeUtc(diagLog, launched.AddSeconds(-30));
        string diag = LoaderHygiene.FormatNoConfirmDiagnostics(diagClient, launched, CorePayload);
        Check(diag.Contains("winhttp.dll=present"), "NoConfirm diagnostics reports winhttp.dll present");
        Check(diag.Contains("doorstop_config.ini=missing"), "NoConfirm diagnostics reports missing doorstop_config.ini");
        Check(diag.Contains("LogOutput.log=stale"), "NoConfirm diagnostics marks stale LogOutput.log");
        Check(diag.Contains("loader boom") && diag.Contains("exiting"), "NoConfirm diagnostics includes error and tail lines");
        Check(diag.Contains("plugins=[SoloStone.Plugin.dll]") && diag.Contains("core=[BepInEx.dll]")
            && diag.Contains("patchers=[Extra.dll]") && diag.Contains("cache=[chainloader.dat]"),
            "NoConfirm diagnostics lists loader directories");
        Check(diag.Contains("strayRootProxies=[winmm.dll]"), "NoConfirm diagnostics lists stray root proxy DLLs");
        Check(diag.Contains("strayLoader=[") && diag.Contains("Extra.dll"), "NoConfirm diagnostics reports stray loader files");

        // Fresh LogOutput.log & capped output for huge logs/dirs.
        File.WriteAllText(diagLog, string.Join("\n", Enumerable.Range(0, 100).Select(i => "line-" + i + " " + new string('x', 80))));
        File.SetLastWriteTimeUtc(diagLog, launched.AddSeconds(5));
        for (int i = 0; i < 30; i++) WriteRel(diagClient, "BepInEx/cache/item_" + i.ToString("D2") + ".dat", "c");
        string diagFresh = LoaderHygiene.FormatNoConfirmDiagnostics(diagClient, launched, CorePayload);
        Check(diagFresh.Contains("LogOutput.log=fresh"), "NoConfirm diagnostics marks fresh LogOutput.log");
        Check(diagFresh.Length < 4096, "NoConfirm diagnostics caps log snippet and listings safely");
        Check(diagFresh.Contains("more)"), "NoConfirm diagnostics truncates large directory listings");

        // 4. Integration with UpdateEngine FinishForward and Undo: clears stale loader cache, preserves board art, warns on stray.
        var f = NewFixture(temp);
        string staleCacheFile = Path.Combine(f.Client, "BepInEx", "cache", "chainloader.dat");
        string boardArtFile = Path.Combine(f.Client, "BepInEx", "cache", "SoloStoneBoardArt", "board_7.png");
        WriteRel(f.Client, "BepInEx/cache/chainloader.dat", "stale");
        WriteRel(f.Client, "BepInEx/cache/SoloStoneBoardArt/board_7.png", "keep-plate");
        WriteRel(f.Client, "BepInEx/plugins/StrayMod.dll", "stray");
        var v2 = BuildRelease(f, "2.0.0");
        var eng = f.Engine();
        string staged = eng.Stage(ZipOf(f, "2.0.0"), v2);
        Check(Directory.Exists(staged), "staged 2.0.0 for hygiene test");
        var swap = eng.Apply(v2, false);
        Check(swap.Outcome == UpdateOutcome.Swapped, "upgrade to 2.0.0 swapped");
        Check(!File.Exists(staleCacheFile), "FinishForward cleared stale BepInEx/cache loader file");
        Check(File.ReadAllText(boardArtFile) == "keep-plate", "FinishForward preserved SoloStoneBoardArt");
        Check(File.ReadAllText(InstallerLog.PathOf(f.Root)).Contains("StrayMod.dll"), "FinishForward warned about stray loader file");

        // 5. Unconfirmed post-upgrade exit 0 handling (no false auto-rollback, actionable guidance when loader never started).
        Check(Health.Classify(false, false, 0) == HealthOutcome.NoEvidence, "exit 0 remains NoEvidence without auto-rollback");
        string reports = Path.Combine(f.Root, "reports");
        Directory.CreateDirectory(reports);
        DateTime startUtc = DateTime.UtcNow;
        string runId = "run-hygiene-1";
        string clientLog = Path.Combine(f.Client, "BepInEx", "LogOutput.log");
        WriteRel(f.Client, "BepInEx/LogOutput.log", "old run");
        File.SetLastWriteTimeUtc(clientLog, startUtc.AddMinutes(-5));
        string guidance = eng.UnconfirmedUpgradeMessage(reports, runId, f.Client, startUtc);
        Check(guidance != null && guidance.Contains("Roll back to 1.0.0") && guidance.Contains("2.0.0") && guidance.Contains("installer.log"),
            "unconfirmed post-upgrade exit 0 with stale log and missing stage surfaces rollback guidance");
        // Fresh LogOutput.log suppresses the loader-never-started rollback nudge.
        File.SetLastWriteTimeUtc(clientLog, startUtc.AddSeconds(1));
        Check(eng.UnconfirmedUpgradeMessage(reports, runId, f.Client, startUtc) == null,
            "fresh LogOutput.log suppresses unconfirmed-upgrade loader nudge");
        // Stale log but valid startup-stage.txt for this run suppresses the nudge.
        File.SetLastWriteTimeUtc(clientLog, startUtc.AddMinutes(-5));
        File.WriteAllLines(Path.Combine(reports, StartupStage.FileName), new[] { runId, StartupStage.Cards });
        Check(eng.UnconfirmedUpgradeMessage(reports, runId, f.Client, startUtc) == null,
            "matching startup-stage.txt suppresses unconfirmed-upgrade loader nudge");
        // Mismatched runId in startup-stage.txt does NOT suppress the nudge.
        File.WriteAllLines(Path.Combine(reports, StartupStage.FileName), new[] { "other-run", StartupStage.Cards });
        Check(eng.UnconfirmedUpgradeMessage(reports, runId, f.Client, startUtc) != null,
            "stale startup-stage.txt from another run does not suppress rollback guidance");

        // Undo also clears stale loader cache and preserves SoloStoneBoardArt.
        WriteRel(f.Client, "BepInEx/cache/undo_stale.dat", "stale-after-swap");
        var hr = eng.ReportHealth(HealthOutcome.Failed, "boom");
        Check(hr.Restored, "Undo restored 1.0.0 after failed health");
        Check(!File.Exists(Path.Combine(f.Client, "BepInEx", "cache", "undo_stale.dat")), "Undo cleared stale BepInEx/cache loader file");
        Check(File.ReadAllText(boardArtFile) == "keep-plate", "Undo preserved SoloStoneBoardArt");
        // After confirmation/undo (no Swapped journal), unconfirmed-upgrade message is null.
        Check(eng.UnconfirmedUpgradeMessage(reports, runId, f.Client, startUtc) == null,
            "no unconfirmed-upgrade guidance when no Swapped journal is active");

        // 6. StageFromDirectory flushes and CopyFresh strips read-only attributes.
        var f2 = NewFixture(temp);
        string srcApp = Path.Combine(f2.Base, "dir-stage-2.0.0");
        WriteAppTree(srcApp, "2.0.0", 15, "plugin 2.0.0", new[] { "NewOnly.dll" }, null);
        File.SetAttributes(Path.Combine(srcApp, "SoloStone.exe"), FileAttributes.ReadOnly);
        var relDir = new LatestRelease { Version = "2.0.0", SaveSchema = 15 };
        var eng2 = f2.Engine();
        string stagedDir = eng2.StageFromDirectory(srcApp, relDir);
        Check(Directory.Exists(stagedDir), "StageFromDirectory staged app cleanly");
        File.SetAttributes(Path.Combine(stagedDir, "payload", "BepInEx", "plugins", "SoloStone.Plugin.dll"), FileAttributes.ReadOnly);
        var swap2 = eng2.Apply(relDir, false);
        Check(swap2.Outcome == UpdateOutcome.Swapped, "upgrade from StageFromDirectory succeeded");
        string installedPlugin = Path.Combine(f2.Client, "BepInEx", "plugins", "SoloStone.Plugin.dll");
        Check((File.GetAttributes(installedPlugin) & FileAttributes.ReadOnly) == 0,
            "CopyFresh stream-copy strips read-only attribute from installed payload");
        Check((File.GetAttributes(Path.Combine(f2.App, "SoloStone.exe")) & FileAttributes.ReadOnly) == 0,
            "CopyFresh stream-copy strips read-only attribute from installed launcher");
        // Reset read-only attributes in temp so fixture cleanup always succeeds.
        File.SetAttributes(Path.Combine(srcApp, "SoloStone.exe"), FileAttributes.Normal);

        // 7. OfflineProbe.Awake wraps StartupTiming.Begin inside try so any failure routes to Fatal().
        string probePath = Path.Combine(AppContext.BaseDirectory, "plugin-source", "OfflineProbe.cs");
        string probe = File.ReadAllText(probePath);
        int awakeAt = probe.IndexOf("private void Awake()", StringComparison.Ordinal);
        string awakeBody = probe.Substring(awakeAt, probe.IndexOf("private void Fatal", awakeAt, StringComparison.Ordinal) - awakeAt);
        Check(awakeBody.IndexOf("try", StringComparison.Ordinal) < awakeBody.IndexOf("StartupTiming.Begin", StringComparison.Ordinal),
            "OfflineProbe.Awake calls StartupTiming.Begin inside try block");
        Check(awakeBody.Contains("catch (Exception error) { Fatal(error); }"),
            "OfflineProbe.Awake routes exceptions to Fatal()");

        // 8. FormatNoConfirmDiagnostics includes Unity.log freshness/tail/missing/symlink handling.
        string unityLog = Path.Combine(root, "reports", "Unity.log");
        Directory.CreateDirectory(Path.GetDirectoryName(unityLog));
        File.WriteAllText(unityLog, "Initialize engine version\nDirect3D 11\nCrash or quit line\n");
        File.SetLastWriteTimeUtc(unityLog, launched.AddSeconds(2));
        string diagWithUnity = LoaderHygiene.FormatNoConfirmDiagnostics(diagClient, launched, CorePayload, unityLog);
        Check(diagWithUnity.Contains("Unity.log=fresh") && diagWithUnity.Contains("Crash or quit line"),
            "NoConfirm diagnostics includes fresh Unity.log tail");
        File.SetLastWriteTimeUtc(unityLog, launched.AddHours(-2));
        string diagStaleUnity = LoaderHygiene.FormatNoConfirmDiagnostics(diagClient, launched, CorePayload, unityLog);
        Check(diagStaleUnity.Contains("Unity.log=stale"),
            "NoConfirm diagnostics marks stale Unity.log");
        string diagMissingUnity = LoaderHygiene.FormatNoConfirmDiagnostics(diagClient, launched, CorePayload, Path.Combine(root, "no-such-unity.log"));
        Check(diagMissingUnity.Contains("Unity.log=missing"),
            "NoConfirm diagnostics marks missing Unity.log");
        string unityLink = Path.Combine(root, "linked-unity.log");
        if (LinkFile(unityLink, unityLog, "NoConfirm diagnostics skips symlinked Unity.log"))
        {
            string diagLinkedUnity = LoaderHygiene.FormatNoConfirmDiagnostics(diagClient, launched, CorePayload, unityLink);
            Check(diagLinkedUnity.Contains("Unity.log=unreadable("),
                "NoConfirm diagnostics refuses symlinked Unity.log");
            File.Delete(unityLink);
        }

        // 9. DiagnosticLogExport: collects expected logs, newest 2 game log folders, truncates, redacts short username safely, excludes saves, works without install.json.
        string expRoot = Safety.Canonical(Path.Combine(root, "export-root"));
        string expClient = Safety.Canonical(Path.Combine(root, "export-client"));
        WriteRel(expRoot, "app/release.json", "{\"schema\":1,\"version\":\"0.9.0\",\"saveSchema\":35,\"sourceRevision\":\"abc123\"}");
        string usersPrefix = "C:\\" + "Users\\1";
        // Seed valid install.json referencing expClient (before writing Unity.log/installer.log so we can also verify InstallId + -hs-appcontainer redaction).
        var expRecord = new InstallRecord {
            Schema = InstallRecord.CurrentSchema, InstallId = Guid.NewGuid().ToString("N"), Root = expRoot, ClientPath = expClient,
            Source = Safety.Canonical(Path.Combine(root, "source-hs")), ClientVersion = "37.0.0", ReleaseVersion = "0.9.0",
            Files = new System.Collections.Generic.Dictionary<string, string> { ["Hearthstone.exe"] = new string('A', 64) },
            IdentityFiles = new System.Collections.Generic.Dictionary<string, string>(),
            Payload = new Payload { Schema = 1, DoorstopVersion = "4.5.0", BepInExVersion = "5.4.23.5", SourceRevision = "abc123", Files = new System.Collections.Generic.Dictionary<string, string>() }
        };
        WriteRel(expRoot, "reports/installer.log", "2026-12-30 19:13:11Z  Started " + usersPrefix + "\\AppData\\Local\\SoloStone count=198 id=123 PC=LABBOX1 rule=SoloStone-" + expRecord.InstallId + "-out\n");
        WriteRel(expRoot, "reports/Unity.log", new string('U', 5 * 1024 * 1024) + "\nargs: -hs-appcontainer " + expRecord.InstallId + " END_UNITY_LINE\n");
        WriteRel(expRoot, "reports/startup-stage.txt", "12345678-1234-1234-1234-1234567890ab\nchecking client bindings\n");
        WriteRel(expRoot, "reports/client-check.txt", "ok runId=abcdef-1234 -hs-native-ui-run tok999 -hs-profile-relaunch-token rt888\n");
        WriteRel(expRoot, "saves/profile.xml", "<Secret>do-not-export</Secret>");
        WriteRel(expClient, "winhttp.dll", "loader");
        WriteRel(expClient, "doorstop_config.ini", "[General]\nenabled=true\n");
        WriteRel(expClient, "BepInEx/LogOutput.log", "loaded plugin for " + usersPrefix + "\\Desktop\n");
        WriteRel(expClient, "BepInEx/config/BepInEx.cfg", "[Logging]\n");
        WriteRel(expClient, "BepInEx/plugins/SoloStone.Plugin.dll", "binary");
        WriteRel(expClient, "BepInEx/plugins/LABBOX1_extra.dll", "binary");
        string oldLogDir = Path.Combine(expClient, "Logs", "Hearthstone_2026_12_01_00_00_00");
        string midLogDir = Path.Combine(expClient, "Logs", "Hearthstone_2026_12_29_00_00_00");
        string newLogDir = Path.Combine(expClient, "Logs", "Hearthstone_2026_12_30_00_00_00");
        string oddLogDir = Path.Combine(expClient, "Logs", "Hearthstone_LABBOX1_custom");
        WriteRel(oldLogDir, "Hearthstone.log", "old-game-log");
        WriteRel(midLogDir, "Hearthstone.log", "mid-game-log");
        WriteRel(newLogDir, "Hearthstone.log", "new-game-log");
        WriteRel(oddLogDir, "Hearthstone.log", "odd-game-log");
        Directory.SetLastWriteTimeUtc(oldLogDir, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Directory.SetLastWriteTimeUtc(midLogDir, new DateTime(2026, 12, 29, 0, 0, 0, DateTimeKind.Utc));
        Directory.SetLastWriteTimeUtc(newLogDir, new DateTime(2026, 12, 30, 0, 0, 0, DateTimeKind.Utc));
        Directory.SetLastWriteTimeUtc(oddLogDir, new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc));

        Atomic.Save(Path.Combine(expRoot, "install.json"), expRecord);
        WriteRel(expClient, InstallRecord.Marker, expRecord.InstallId);

        // Symlinked client-check.txt must be skipped safely.
        string checkPath = Path.Combine(expRoot, "reports", "client-check.txt");
        File.Delete(checkPath);
        string realCheck = Path.Combine(root, "real-check.txt");
        File.WriteAllText(realCheck, "outside");
        bool linkedCheck = LinkFile(checkPath, realCheck, "DiagnosticLogExport skips symlinked log");

        string zipOut = Path.Combine(root, "exported-logs.zip");
        var exported = DiagnosticLogExport.Export(expRoot, zipOut, usersPrefix, usersPrefix + "\\AppData\\Local", "1", "LABBOX1");
        Check(File.Exists(exported.ZipPath) && exported.EntryCount >= 8, "DiagnosticLogExport creates zip with expected entries");
        using (var za = System.IO.Compression.ZipFile.OpenRead(exported.ZipPath))
        {
            Check(za.GetEntry("summary.json") != null, "export zip includes summary.json");
            Check(za.GetEntry("saves/profile.xml") == null && za.Entries.All(e => !e.FullName.Contains("profile.xml") && !e.FullName.EndsWith(".dll")),
                "export zip excludes saves and binaries");
            Check(za.GetEntry("game/Hearthstone_2026_12_30_00_00_00/Hearthstone.log") != null
                && za.GetEntry("game/Hearthstone_2026_12_29_00_00_00/Hearthstone.log") != null
                && za.GetEntry("game/Hearthstone_2026_12_01_00_00_00/Hearthstone.log") == null
                && za.GetEntry("game/Hearthstone_LABBOX1_custom/Hearthstone.log") == null,
                "export zip includes only the 2 newest timestamped game log folders");
            using (var sr = new StreamReader(za.GetEntry("launcher/startup-stage.txt").Open()))
            {
                string stTxt = sr.ReadToEnd();
                Check(stTxt.Contains("<RUN_ID>") && !stTxt.Contains("12345678-1234-1234-1234-1234567890ab"),
                    "export redacts GUID run ID in startup-stage.txt");
            }
            using (var sr = new StreamReader(za.GetEntry("launcher/installer.log").Open()))
            {
                string logTxt = sr.ReadToEnd();
                Check(logTxt.Contains("<LOCALAPPDATA>") && logTxt.Contains("count=198") && logTxt.Contains("id=123") && logTxt.Contains("PC=<MACHINE>") && !logTxt.Contains("LABBOX1") && !logTxt.Contains(expRecord.InstallId) && logTxt.Contains("<INSTALL_ID>"),
                    "short username redaction preserves numbers while redacting paths, machine name, and installId");
            }
            using (var sr = new StreamReader(za.GetEntry("launcher/Unity.log").Open()))
            {
                string uTxt = sr.ReadToEnd();
                Check(uTxt.Contains("truncated to last") && uTxt.Contains("END_UNITY_LINE") && !uTxt.Contains(expRecord.InstallId) && uTxt.Contains("-hs-appcontainer <REDACTED>"),
                    "oversized Unity.log keeps tail with truncation marker and redacts -hs-appcontainer installId");
            }
            using (var sr = new StreamReader(za.GetEntry("summary.json").Open()))
            {
                string sTxt = sr.ReadToEnd();
                Check(!sTxt.Contains(expRecord.InstallId) && !sTxt.Contains("LABBOX1") && sTxt.Contains("<MACHINE>_extra.dll")
                    && sTxt.Contains("\"protectionMode\":\"WindowsFirewall\"") && sTxt.Contains("Hearthstone_2026_12_30_00_00_00"),
                    "summary.json omits installId, redacts layout names, and records protectionMode and entries");
                if (linkedCheck) Check(za.GetEntry("launcher/client-check.txt") == null && sTxt.Contains("skipped_link"),
                    "export skips symlinked file and records skipped_link status");
            }
        }

        // Redaction unit checks: 1-char Windows user path (raw & JSON-escaped), MACHINE\user, -hs-appcontainer, and >=4 char username.
        string redShort = DiagnosticLogExport.RedactText(usersPrefix + "\\foo C:\\\\Users\\\\1\\\\bar LABBOX1\\1 bar=1 baz=1234", null, null, "1", "LABBOX1");
        Check(redShort == "C:\\" + "Users\\<USER>\\foo C:\\\\Users\\\\<USER>\\\\bar <MACHINE>\\<USER> bar=1 baz=1234",
            "RedactText redacts 1-char username in raw/JSON Users paths and MACHINE\\user without corrupting numbers");
        string redLong = DiagnosticLogExport.RedactText(@"Hello Alice from ALICE on MYPC-01 -hs-native-ui-run abc-123 -hs-profile-relaunch-token tok-99 -hs-appcontainer inst-42 runId=r-77", null, null, "alice", "mypc-01", "inst-42");
        Check(redLong == "Hello <USER> from <USER> on <MACHINE> -hs-native-ui-run <REDACTED> -hs-profile-relaunch-token <REDACTED> -hs-appcontainer <REDACTED> runId=<REDACTED>",
            "RedactText redacts long username, machine name, launch tokens, and appcontainer installId");

        // Destination inside saves/app/client (including non-existent subdirectories) is refused.
        bool refused = false;
        try { DiagnosticLogExport.Export(expRoot, Path.Combine(expRoot, "saves", "bad.zip")); }
        catch (InvalidOperationException) { refused = true; }
        Check(refused, "DiagnosticLogExport refuses writing zip inside saves folder");
        bool refusedSub = false;
        string forbiddenSub = Path.Combine(expRoot, "saves", "nested-not-created");
        try { DiagnosticLogExport.Export(expRoot, Path.Combine(forbiddenSub, "bad.zip")); }
        catch (InvalidOperationException) { refusedSub = true; }
        Check(refusedSub && !Directory.Exists(forbiddenSub), "DiagnosticLogExport refuses writing zip into non-existent subdirectory inside saves folder");

        // Export still works cleanly when install.json is missing.
        string bareRoot = Path.Combine(root, "bare-root");
        WriteRel(bareRoot, "reports/installer.log", "preflight failed before install\n");
        string bareZip = Path.Combine(root, "bare-logs.zip");
        var bareResult = DiagnosticLogExport.Export(bareRoot, bareZip);
        Check(File.Exists(bareResult.ZipPath), "DiagnosticLogExport works without install.json");
        using (var za = System.IO.Compression.ZipFile.OpenRead(bareResult.ZipPath))
        using (var sr = new StreamReader(za.GetEntry("summary.json").Open()))
            Check(sr.ReadToEnd().Contains("install.json missing") && za.GetEntry("launcher/installer.log") != null,
                "export without install.json still includes installer.log and records installError");
    }
}
