using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;

namespace SoloStone
{
    public sealed class DiagnosticLogExportResult
    {
        public string ZipPath;
        public int EntryCount;
        public long TotalBytes;
        public string Message;
    }

    [DataContract]
    internal sealed class DiagnosticExportEntry
    {
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "status")] public string Status;
        [DataMember(Name = "originalBytes")] public long OriginalBytes;
        [DataMember(Name = "writtenBytes")] public long WrittenBytes;
        [DataMember(Name = "truncated")] public bool Truncated;
        [DataMember(Name = "mtimeUtc", EmitDefaultValue = false)] public string MtimeUtc;
    }

    [DataContract]
    internal sealed class DiagnosticInstallSummary
    {
        [DataMember(Name = "releaseVersion", EmitDefaultValue = false)] public string ReleaseVersion;
        [DataMember(Name = "clientVersion", EmitDefaultValue = false)] public string ClientVersion;
        [DataMember(Name = "sandbox", EmitDefaultValue = false)] public string Sandbox;
        [DataMember(Name = "protectionMode", EmitDefaultValue = false)] public string ProtectionMode;
        [DataMember(Name = "sameDrive")] public bool SameDrive;
        [DataMember(Name = "root", EmitDefaultValue = false)] public string Root;
        [DataMember(Name = "client", EmitDefaultValue = false)] public string Client;
        [DataMember(Name = "source", EmitDefaultValue = false)] public string Source;
        [DataMember(Name = "payloadDoorstopVersion", EmitDefaultValue = false)] public string PayloadDoorstopVersion;
        [DataMember(Name = "payloadBepInExVersion", EmitDefaultValue = false)] public string PayloadBepInExVersion;
    }

    [DataContract]
    internal sealed class DiagnosticClientLayout
    {
        [DataMember(Name = "winhttpPresent")] public bool WinhttpPresent;
        [DataMember(Name = "winhttpBytes")] public long WinhttpBytes;
        [DataMember(Name = "winhttpSha256", EmitDefaultValue = false)] public string WinhttpSha256;
        [DataMember(Name = "doorstopConfigPresent")] public bool DoorstopConfigPresent;
        [DataMember(Name = "doorstopConfigBytes")] public long DoorstopConfigBytes;
        [DataMember(Name = "plugins")] public string[] Plugins;
        [DataMember(Name = "core")] public string[] Core;
        [DataMember(Name = "patchers")] public string[] Patchers;
        [DataMember(Name = "cache")] public string[] Cache;
        [DataMember(Name = "strayRootProxies")] public string[] StrayRootProxies;
        [DataMember(Name = "strayLoader")] public string[] StrayLoader;
    }

    [DataContract]
    internal sealed class DiagnosticJournalSummary
    {
        [DataMember(Name = "from", EmitDefaultValue = false)] public string From;
        [DataMember(Name = "to", EmitDefaultValue = false)] public string To;
        [DataMember(Name = "phase", EmitDefaultValue = false)] public string Phase;
        [DataMember(Name = "health", EmitDefaultValue = false)] public string Health;
        [DataMember(Name = "retries")] public int Retries;
        [DataMember(Name = "holdReason", EmitDefaultValue = false)] public string HoldReason;
        [DataMember(Name = "started")] public int Started;
        [DataMember(Name = "moveCount")] public int MoveCount;
    }

    [DataContract]
    internal sealed class DiagnosticHeldSummary
    {
        [DataMember(Name = "version", EmitDefaultValue = false)] public string Version;
        [DataMember(Name = "reason", EmitDefaultValue = false)] public string Reason;
        [DataMember(Name = "retries")] public int Retries;
        [DataMember(Name = "utc", EmitDefaultValue = false)] public string Utc;
    }

    [DataContract]
    internal sealed class DiagnosticExportSummary
    {
        [DataMember(Name = "schema")] public int Schema = 1;
        [DataMember(Name = "exportedUtc")] public string ExportedUtc;
        [DataMember(Name = "osVersion")] public string OsVersion;
        [DataMember(Name = "is64BitOs")] public bool Is64BitOs;
        [DataMember(Name = "is64BitProcess")] public bool Is64BitProcess;
        [DataMember(Name = "launcherVersion", EmitDefaultValue = false)] public string LauncherVersion;
        [DataMember(Name = "install", EmitDefaultValue = false)] public DiagnosticInstallSummary Install;
        [DataMember(Name = "installError", EmitDefaultValue = false)] public string InstallError;
        [DataMember(Name = "clientLayout", EmitDefaultValue = false)] public DiagnosticClientLayout ClientLayout;
        [DataMember(Name = "journal", EmitDefaultValue = false)] public DiagnosticJournalSummary Journal;
        [DataMember(Name = "held", EmitDefaultValue = false)] public DiagnosticHeldSummary Held;
        [DataMember(Name = "entries")] public List<DiagnosticExportEntry> Entries = new List<DiagnosticExportEntry>();
    }

    // Read-only diagnostic bundle builder. Never touches saves, backups, or game binaries, and fails safe on missing/locked files.
    public static class DiagnosticLogExport
    {
        public const int MaxZipBytes = 16 * 1024 * 1024;
        const int MaxInstallerLogBytes = 2 * 1024 * 1024;
        const int MaxUnityLogBytes = 4 * 1024 * 1024;
        const int MaxBepInExLogBytes = 4 * 1024 * 1024;
        const int MaxSmallTextBytes = 256 * 1024;
        const int MaxTinyTextBytes = 64 * 1024;
        const int MaxGameLogFileBytes = 1 * 1024 * 1024;
        const int MaxGameLogsTotalBytes = 6 * 1024 * 1024;
        const int MaxGameLogFolders = 2;

        static readonly Regex GameLogFolderShape = new Regex(@"^Hearthstone_\d{4}_\d{2}_\d{2}_\d{2}_\d{2}_\d{2}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex SecretArgPattern = new Regex(@"(-hs-(?:native-ui-run|profile-relaunch-token|profile-previous-run|appcontainer)\s+)(?:""[^""]*""|\S+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex RunIdKvPattern = new Regex(@"\b(runId=)[^\s,;""')]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex GuidLinePattern = new Regex(@"^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}(?=\r?$)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);

        sealed class RedactionContext
        {
            public string UserProfile;
            public string LocalAppData;
            public string UserName;
            public string MachineName;
            public string InstallId;
        }

        static RedactionContext CurrentRedaction() => new RedactionContext {
            UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            UserName = Environment.UserName,
            MachineName = Environment.MachineName
        };

        public static string RedactText(string text, string userProfile, string localAppData, string userName, string machineName)
            => RedactText(text, userProfile, localAppData, userName, machineName, null);

        public static string RedactText(string text, string userProfile, string localAppData, string userName, string machineName, string installId)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            string result = text;
            result = ReplacePathPrefix(result, localAppData, "<LOCALAPPDATA>");
            result = ReplacePathPrefix(result, userProfile, "<USER_PROFILE>");
            if (!string.IsNullOrEmpty(machineName) && machineName.Length >= 3)
                result = ReplaceIgnoreCase(result, machineName, "<MACHINE>");
            if (!string.IsNullOrEmpty(userName))
            {
                string escaped = Regex.Escape(userName);
                result = Regex.Replace(result, @"(\\\\|[\\/])Users(\\\\|[\\/])" + escaped + @"(?=[\\/""'\s,;:)]|$)", "$1Users$2<USER>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (!string.IsNullOrEmpty(machineName))
                    result = Regex.Replace(result, @"(<MACHINE>|" + Regex.Escape(machineName) + @")(\\\\|\\)" + escaped + @"(?=[\\/""'\s,;:)]|$)", "$1$2<USER>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (userName.Length >= 4)
                    result = ReplaceIgnoreCase(result, userName, "<USER>");
            }
            if (!string.IsNullOrEmpty(installId))
                result = ReplaceIgnoreCase(result, installId, "<INSTALL_ID>");
            result = SecretArgPattern.Replace(result, "$1<REDACTED>");
            result = RunIdKvPattern.Replace(result, "$1<REDACTED>");
            return result;
        }

        static string RedactStartupStage(string text, RedactionContext ctx)
        {
            string redacted = Redact(text, ctx);
            if (string.IsNullOrEmpty(redacted)) return redacted;
            return GuidLinePattern.Replace(redacted, "<RUN_ID>");
        }

        static string ReplacePathPrefix(string text, string prefix, string placeholder)
        {
            if (string.IsNullOrEmpty(prefix)) return text;
            string normalized = prefix.TrimEnd('\\', '/');
            if (normalized.Length < 3) return text;
            string back = normalized.Replace('/', '\\');
            string escapedBack = back.Replace("\\", "\\\\");
            string forward = normalized.Replace('\\', '/');
            text = ReplaceIgnoreCase(text, escapedBack, placeholder);
            text = ReplaceIgnoreCase(text, back, placeholder);
            if (!string.Equals(back, forward, StringComparison.Ordinal))
                text = ReplaceIgnoreCase(text, forward, placeholder);
            return text;
        }

        static string ReplaceIgnoreCase(string input, string target, string replacement)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(target)) return input;
            return Regex.Replace(input, Regex.Escape(target), replacement, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static string Redact(string value, RedactionContext ctx) =>
            value == null ? null : RedactText(value, ctx.UserProfile, ctx.LocalAppData, ctx.UserName, ctx.MachineName, ctx.InstallId);

        static string ResolveCandidate(string path)
        {
            try { return PhysicalPaths.Resolve(path); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException || e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { }
            return path;
        }

        static string ValidateDestination(string root, string client, string localAppData, string destinationZip)
        {
            if (string.IsNullOrWhiteSpace(destinationZip))
                throw new InvalidOperationException("Choose a file location for the diagnostic log zip.");
            string full;
            try { full = Path.GetFullPath(destinationZip); }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                throw new InvalidOperationException("Choose a valid file path for the diagnostic log zip.", e);
            }
            if (!string.Equals(Path.GetExtension(full), ".zip", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Diagnostic logs must be saved as a .zip file.");
            Safety.NoLinks(full);
            string resolvedFull = ResolveCandidate(full);
            string defaultSaves = !string.IsNullOrEmpty(localAppData) ? PublicNames.SaveRoot(localAppData) : null;
            string[] forbidden = {
                Path.Combine(root, "app"),
                Path.Combine(root, PublicNames.SavesFolder),
                Path.Combine(root, "backups"),
                defaultSaves,
                client
            };
            foreach (string folder in forbidden)
            {
                if (string.IsNullOrEmpty(folder)) continue;
                string resolvedFolder = ResolveCandidate(folder);
                if (Safety.Within(full, folder) || Safety.Within(resolvedFull, resolvedFolder))
                    throw new InvalidOperationException("Save the diagnostic log zip outside SoloStone's app, game copy, saves, and backups folders.");
            }
            string parent = Path.GetDirectoryName(full);
            if (string.IsNullOrEmpty(parent))
                throw new InvalidOperationException("Choose a valid folder for the diagnostic log zip.");
            Directory.CreateDirectory(parent);
            return full;
        }

        static bool SameDrive(string a, string b)
        {
            try
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
                return Safety.Same(Path.GetPathRoot(Path.GetFullPath(a)), Path.GetPathRoot(Path.GetFullPath(b)));
            }
            catch (Exception e) when (e is ArgumentException || e is PathTooLongException || e is NotSupportedException)
            {
                return false;
            }
        }

        public static DiagnosticLogExportResult Export(string root, string destinationZip)
            => Export(root, destinationZip, null, null, null, null);

        internal static DiagnosticLogExportResult Export(string root, string destinationZip, string userProfile, string localAppData, string userName, string machineName)
        {
            root = Safety.Canonical(root);
            var ctx = userProfile != null || localAppData != null || userName != null || machineName != null
                ? new RedactionContext { UserProfile = userProfile, LocalAppData = localAppData, UserName = userName, MachineName = machineName }
                : CurrentRedaction();

            var summary = new DiagnosticExportSummary {
                Schema = 1,
                ExportedUtc = DateTime.UtcNow.ToString("o"),
                OsVersion = Environment.OSVersion.ToString(),
                Is64BitOs = Environment.Is64BitOperatingSystem,
                Is64BitProcess = Environment.Is64BitProcess
            };

            try
            {
                var rel = ReleaseInfo.TryRead(Path.Combine(root, "app"));
                if (rel != null) summary.LauncherVersion = rel.Version;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }

            InstallRecord record = null;
            string client = null;
            string installPath = Path.Combine(root, "install.json");
            try
            {
                Safety.NoLinks(installPath);
                if (File.Exists(installPath))
                {
                    record = InstallRecord.Load(root);
                    ctx.InstallId = record.InstallId;
                    client = record.Client;
                    string protectionMode = null;
                    try
                    {
                        protectionMode = record.Sandbox != null ? "Sandbox" : (OfflineProtection.Selected(record) ? "AppContainer" : "WindowsFirewall");
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
                    {
                        protectionMode = "unknown";
                    }
                    summary.Install = new DiagnosticInstallSummary {
                        ReleaseVersion = record.ReleaseVersion,
                        ClientVersion = record.ClientVersion,
                        Sandbox = record.Sandbox,
                        ProtectionMode = protectionMode,
                        SameDrive = SameDrive(root, record.Client),
                        Root = Redact(record.Root, ctx),
                        Client = Redact(record.Client, ctx),
                        Source = Redact(record.Source, ctx),
                        PayloadDoorstopVersion = record.Payload?.DoorstopVersion,
                        PayloadBepInExVersion = record.Payload?.BepInExVersion
                    };
                }
                else
                {
                    summary.InstallError = "install.json missing";
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                summary.InstallError = Redact(e.Message, ctx);
            }

            string dest = ValidateDestination(root, client, ctx.LocalAppData, destinationZip);

            try
            {
                string journalPath = Path.Combine(root, "updates", "journal.json");
                Safety.NoLinks(journalPath);
                var journal = File.Exists(journalPath) ? Atomic.TryRead<SwapJournal>(journalPath) : null;
                if (journal != null)
                {
                    summary.Journal = new DiagnosticJournalSummary {
                        From = journal.From,
                        To = journal.To,
                        Phase = journal.Phase,
                        Health = journal.Health,
                        Retries = journal.Retries,
                        HoldReason = Redact(journal.HoldReason, ctx),
                        Started = journal.Started,
                        MoveCount = journal.Moves?.Count ?? 0
                    };
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }

            try
            {
                string heldPath = Path.Combine(root, "state", "held.json");
                Safety.NoLinks(heldPath);
                var held = File.Exists(heldPath) ? Atomic.TryRead<HeldUpdate>(heldPath) : null;
                if (held != null)
                {
                    summary.Held = new DiagnosticHeldSummary {
                        Version = held.Version,
                        Reason = Redact(held.Reason, ctx),
                        Retries = held.Retries,
                        Utc = held.Utc
                    };
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }

            if (!string.IsNullOrEmpty(client) && Directory.Exists(client))
                summary.ClientLayout = CollectClientLayout(client, record?.Payload?.Files?.Keys, ctx);

            string temp = dest + "." + Guid.NewGuid().ToString("N") + ".solostone-tmp";
            Safety.NoLinks(temp);
            bool created = false;
            try
            {
                using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    created = true;
                    using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, true))
                    {
                        string reports = Path.Combine(root, "reports");
                        AddTextFile(archive, summary.Entries, "launcher/installer.log", Path.Combine(reports, "installer.log"), MaxInstallerLogBytes, ctx);
                        AddTextFile(archive, summary.Entries, "launcher/Unity.log", Path.Combine(reports, "Unity.log"), MaxUnityLogBytes, ctx);
                        AddTextFile(archive, summary.Entries, "launcher/startup-stage.txt", Path.Combine(reports, "startup-stage.txt"), MaxTinyTextBytes, ctx, isStartupStage: true);
                        AddTextFile(archive, summary.Entries, "launcher/client-check.txt", Path.Combine(reports, "client-check.txt"), MaxSmallTextBytes, ctx);

                        if (!string.IsNullOrEmpty(client))
                        {
                            AddTextFile(archive, summary.Entries, "bepinex/LogOutput.log", Path.Combine(client, "BepInEx", "LogOutput.log"), MaxBepInExLogBytes, ctx);
                            AddTextFile(archive, summary.Entries, "bepinex/BepInEx.cfg", Path.Combine(client, "BepInEx", "config", "BepInEx.cfg"), MaxSmallTextBytes, ctx);
                            AddTextFile(archive, summary.Entries, "bepinex/doorstop_config.ini", Path.Combine(client, "doorstop_config.ini"), MaxTinyTextBytes, ctx);
                            AddGameLogs(archive, summary.Entries, Path.Combine(client, "Logs"), ctx);
                        }

                        var summaryBytes = JsonBytes.ToBytes(summary);
                        var entry = archive.CreateEntry("summary.json", CompressionLevel.Optimal);
                        using (var output = entry.Open()) output.Write(summaryBytes, 0, summaryBytes.Length);
                    }
                    fs.Flush(Atomic.FlushToDisk);
                }

                long zipBytes = new FileInfo(temp).Length;
                if (zipBytes > MaxZipBytes)
                    throw new InvalidOperationException("The diagnostic log archive exceeded the size limit (" + MaxZipBytes + " bytes).");

                int count;
                using (var check = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var archive = new ZipArchive(check, ZipArchiveMode.Read))
                {
                    if (archive.GetEntry("summary.json") == null)
                        throw new InvalidOperationException("The diagnostic log archive is incomplete.");
                    count = archive.Entries.Count;
                }

                Atomic.Publish(temp, dest);
                created = false;
                return new DiagnosticLogExportResult {
                    ZipPath = dest,
                    EntryCount = count,
                    TotalBytes = zipBytes,
                    Message = "Diagnostic logs exported to " + dest + " (" + count + " files)."
                };
            }
            catch
            {
                if (created)
                {
                    try { Atomic.DeleteWritable(temp); }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
                }
                throw;
            }
        }

        static string[] RedactArray(string[] items, RedactionContext ctx) =>
            items == null ? new string[0] : items.Select(item => Redact(item, ctx)).ToArray();

        static DiagnosticClientLayout CollectClientLayout(string client, IEnumerable<string> expectedPayload, RedactionContext ctx)
        {
            var layout = new DiagnosticClientLayout();
            string winhttp = Path.Combine(client, "winhttp.dll");
            try
            {
                Safety.NoLinks(winhttp);
                if (File.Exists(winhttp))
                {
                    ConfigRepair.RequireSingleLink(winhttp);
                    layout.WinhttpPresent = true;
                    layout.WinhttpBytes = new FileInfo(winhttp).Length;
                    layout.WinhttpSha256 = Hashes.FileHash(winhttp);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }

            string doorstop = Path.Combine(client, "doorstop_config.ini");
            try
            {
                Safety.NoLinks(doorstop);
                if (File.Exists(doorstop))
                {
                    ConfigRepair.RequireSingleLink(doorstop);
                    layout.DoorstopConfigPresent = true;
                    layout.DoorstopConfigBytes = new FileInfo(doorstop).Length;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }

            layout.Plugins = RedactArray(LoaderHygiene.ListDirectoryEntries(Path.Combine(client, "BepInEx", "plugins")), ctx);
            layout.Core = RedactArray(LoaderHygiene.ListDirectoryEntries(Path.Combine(client, "BepInEx", "core")), ctx);
            layout.Patchers = RedactArray(LoaderHygiene.ListDirectoryEntries(Path.Combine(client, "BepInEx", "patchers")), ctx);
            layout.Cache = RedactArray(LoaderHygiene.ListDirectoryEntries(Path.Combine(client, "BepInEx", "cache")), ctx);
            layout.StrayRootProxies = RedactArray(LoaderHygiene.FindRootProxyFiles(client, expectedPayload), ctx);
            layout.StrayLoader = RedactArray(expectedPayload != null ? LoaderHygiene.FindStrayFiles(client, expectedPayload) : new string[0], ctx);
            return layout;
        }

        static readonly string[] GameLogFiles = {
            "Hearthstone.log", "LoadingScreen.log", "Login.log",
            "BattleNet.log", "Asset.log", "Net.log", "Power.log"
        };

        static void AddGameLogs(ZipArchive archive, List<DiagnosticExportEntry> entries, string logsDir, RedactionContext ctx)
        {
            try
            {
                Safety.NoLinks(logsDir);
                if (!Directory.Exists(logsDir)) return;
                var candidates = new List<DirectoryInfo>();
                foreach (string dir in Directory.GetDirectories(logsDir))
                {
                    string name = Path.GetFileName(dir);
                    if (!GameLogFolderShape.IsMatch(name)) continue;
                    try
                    {
                        Safety.NoLinks(dir);
                        candidates.Add(new DirectoryInfo(dir));
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }
                }

                int budget = MaxGameLogsTotalBytes;
                foreach (var dir in candidates.OrderByDescending(d => d.LastWriteTimeUtc).ThenByDescending(d => d.Name, StringComparer.OrdinalIgnoreCase).Take(MaxGameLogFolders))
                {
                    foreach (string fileName in GameLogFiles)
                    {
                        if (budget <= 0) break;
                        string path = Path.Combine(dir.FullName, fileName);
                        if (!File.Exists(path)) continue;
                        int cap = Math.Min(MaxGameLogFileBytes, budget);
                        int written = AddTextFile(archive, entries, "game/" + dir.Name + "/" + fileName, path, cap, ctx);
                        budget -= written;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { }
        }

        static int AddTextFile(ZipArchive archive, List<DiagnosticExportEntry> entries, string entryName, string path, int maxTailBytes, RedactionContext ctx, bool isStartupStage = false)
        {
            var meta = new DiagnosticExportEntry { Name = entryName };
            try
            {
                Safety.NoLinks(path);
                if (!File.Exists(path))
                {
                    meta.Status = "missing";
                    entries.Add(meta);
                    return 0;
                }
                ConfigRepair.RequireSingleLink(path);
                var info = new FileInfo(path);
                meta.OriginalBytes = info.Length;
                meta.MtimeUtc = info.LastWriteTimeUtc.ToString("o");
                byte[] raw;
                bool truncated;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = stream.Length;
                    meta.OriginalBytes = len;
                    truncated = len > maxTailBytes;
                    long start = truncated ? len - maxTailBytes : 0;
                    stream.Seek(start, SeekOrigin.Begin);
                    int toRead = (int)(len - start);
                    raw = new byte[toRead];
                    int offset = 0;
                    while (offset < toRead)
                    {
                        int read = stream.Read(raw, offset, toRead - offset);
                        if (read <= 0) break;
                        offset += read;
                    }
                    if (offset != toRead) Array.Resize(ref raw, offset);
                }

                string text = Encoding.UTF8.GetString(raw);
                if (truncated)
                    text = "[... truncated to last " + maxTailBytes + " bytes ...]\r\n" + text;
                string redacted = isStartupStage ? RedactStartupStage(text, ctx) : Redact(text, ctx);
                byte[] bytes = new UTF8Encoding(false).GetBytes(redacted);
                var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                using (var output = entry.Open()) output.Write(bytes, 0, bytes.Length);
                meta.Status = "ok";
                meta.WrittenBytes = bytes.Length;
                meta.Truncated = truncated;
                entries.Add(meta);
                return raw.Length;
            }
            catch (InvalidOperationException)
            {
                meta.Status = "skipped_link";
                entries.Add(meta);
                return 0;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                meta.Status = "unreadable:" + e.GetType().Name;
                entries.Add(meta);
                return 0;
            }
        }
    }
}
