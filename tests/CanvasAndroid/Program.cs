using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Cecil = Mono.Cecil;
using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;

namespace CanvasAndroidTests;

internal static class Program
{
    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception("FAIL: " + message);
    }

    private static byte[] ToUtf8Bytes(JsonNode node) => JsonSerializer.SerializeToUtf8Bytes(node);

    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 3)
        {
            Console.Error.WriteLine("Usage: CanvasAndroid <GCCanvas.dll> <korean_charset_full.txt> <seed-lock.json> [interop-directory]");
            return 2;
        }

        var ui = new Dictionary<string, string>();
        const string initialDownload = "ゲームをプレイするために必要なデータの\nダウンロードを開始します。\n【1,072 MB】\n\n<color=#fb293d>ご利用の通信環境によってはダウンロード時に\n時間がかかる場合がございます。\nWi-Fi環境など、通信環境の良い場所での\nダウンロードをオススメします。</color>";
        foreach (var (jp, expected) in new[]
        {
            (initialDownload,
             "게임 플레이에 필요한 데이터의\n다운로드를 시작합니다.\n【1,072 MB】\n\n<color=#fb293d>이용 중인 통신 환경에 따라 다운로드에\n시간이 걸릴 수 있습니다.\nWi-Fi 등 통신 상태가 좋은 환경에서\n다운로드하는 것을 권장합니다.</color>"),
            ("ゲームをプレイするために必要なデータの\nダウンロードを開始します。\n【256 MB】\n",
             "게임 플레이에 필요한 데이터의\n다운로드를 시작합니다.\n【256 MB】\n"),
            ("ゲームデータの一括ダウンロードができます。\nダウンロードを行ってもよろしいですか？\n【1,072 MB】\n\n<color=#fb293d>※Wi-Fi接続環境下での実行をお勧めします。\n※一括ダウンロードをすることで特定のロードが速くなります。</color>",
             "게임 데이터를 일괄 다운로드할 수 있습니다.\n다운로드하시겠습니까?\n【1,072 MB】\n\n<color=#fb293d>※Wi-Fi에 연결된 환경에서 실행하는 것을 권장합니다.\n※일괄 다운로드를 하면 일부 로딩이 빨라집니다.</color>")
        })
        {
            if (!UiTextLookup.TryTranslate(ui, jp, out var actual) || actual != expected)
                throw new Exception("Download confirmation mismatch: " + jp);
        }
        if (UiTextLookup.TryTranslate(ui, initialDownload + "unexpected", out _))
            throw new Exception("Unexpected download confirmation translation");

        string dllPath = Path.GetFullPath(args[0]);
        string charsetPath = Path.GetFullPath(args[1]);
        string lockPath = Path.GetFullPath(args[2]);
        Check(File.Exists(dllPath), "Missing built GCCanvas.dll: " + dllPath);
        Check(File.Exists(charsetPath), "Missing charset file: " + charsetPath);
        Check(File.Exists(lockPath), "Missing seed-lock.json: " + lockPath);

        JsonNode lockDoc = JsonNode.Parse(File.ReadAllText(lockPath, Encoding.UTF8))!;
        long lockedSeq = lockDoc["sequence"]!.GetValue<long>();
        string lockedCommit = lockDoc["sourceCommit"]!.GetValue<string>();
        string lockedInvSha = lockDoc["inventorySha256"]!.GetValue<string>();
        string lockedFontSha = lockDoc["fontSha256"]!.GetValue<string>().ToLowerInvariant();

        var warnings = new List<string>();
        Logger.WarnSink = msg => warnings.Add(msg);
        Logger.ErrorSink = msg => warnings.Add("ERR:" + msg);

        // 1. Inspect compiled GCCanvas.dll artifact metadata, forbidden deps/defs, and embedded resources
        byte[] embeddedSeedBytes;
        byte[] embeddedFontBytes;
        using (var fs = File.OpenRead(dllPath))
        using (var pe = new PEReader(fs))
        {
            MetadataReader mr = pe.GetMetadataReader();
            Check(mr.GetString(mr.GetAssemblyDefinition().Name) == "GCCanvas", "AssemblyName must be GCCanvas");

            var asmRefs = mr.AssemblyReferences.Select(h => mr.GetString(mr.GetAssemblyReference(h).Name)).ToArray();
            Check(!asmRefs.Any(a => a.Equals("Utility", StringComparison.OrdinalIgnoreCase) ||
                                    a.Equals("GCMod", StringComparison.OrdinalIgnoreCase) ||
                                    a.StartsWith("BepInEx", StringComparison.OrdinalIgnoreCase)),
                "Forbidden assembly reference found: " + string.Join(", ", asmRefs));

            var resNames = mr.ManifestResources.Select(h => mr.GetString(mr.GetManifestResource(h).Name)).ToHashSet();
            foreach (string req in new[]
            {
                "GCCanvas.TitleBreaks",
                "GCCanvas.receipt.dex",
                "GCCanvas.starter.zip",
                "GCCanvas.fonts.rhr-medium-android",
                "GCCanvas.fonts.ResourceHanRounded-OFL.txt",
                "GCCanvas.licenses.gctrans-LICENSE.txt"
            })
            {
                Check(resNames.Contains(req), "Missing embedded resource: " + req);
            }

            var contract = Path.Combine(Path.GetDirectoryName(lockPath)!, "../../../contracts/gacha-title-breaks.tsv");
            Check(ExtractResourceBytes(pe, mr, "GCCanvas.TitleBreaks").SequenceEqual(File.ReadAllBytes(contract)),
                "Android embedded title breaks differ from contract");
            embeddedSeedBytes = ExtractResourceBytes(pe, mr, "GCCanvas.starter.zip");
            embeddedFontBytes = ExtractResourceBytes(pe, mr, "GCCanvas.fonts.rhr-medium-android");
            Check(EditionFormat.Hash(embeddedFontBytes) == lockedFontSha,
                $"Embedded font SHA-256 mismatch against seed-lock.json ({EditionFormat.Hash(embeddedFontBytes)} != {lockedFontSha})");
        }
        Console.WriteLine($"[PASS] 1. Artifact metadata, AsmRef & embedded font lock verified (starter.zip={embeddedSeedBytes.Length:N0} B, font={embeddedFontBytes.Length:N0} B)");

        string tempRoot = Directory.CreateTempSubdirectory("gccanvas-e5-").FullName;
        var server = new MockHandler();
        using var http = new HttpClient(server);
        var activeCaches = new List<TranslationCache>();

        try
        {
            string userData = Path.Combine(tempRoot, "UserData", "GCCanvas");
            string cacheRoot = Path.Combine(userData, "cache", "v1");

            // 2. Offline boot from embedded starter seed pinned exactly to seed-lock.json
            string seedRoot;
            using (var ms = new MemoryStream(embeddedSeedBytes, writable: false))
                seedRoot = StarterSeed.ResolveFromStream(userData, ms);
            using (var ms = new MemoryStream(embeddedSeedBytes, writable: false))
                Check(StarterSeed.VerifyAgainstStream(seedRoot, ms), "Extracted starter seed must match embedded ZIP");

            async Task<TranslationCache> OpenAsync(string mode = "stable", bool localOnly = false)
            {
                var c = new TranslationCache(mode, seedRoot, "ko", http, cacheRoot);
                await c.PrepareStartupAsync(CancellationToken.None, localOnly);
                activeCaches.Add(c);
                return c;
            }

            var offlineBoot = await OpenAsync("offline");
            Check(StableChannel.State(offlineBoot, cacheRoot) == "local", "Expected local for offlineBoot");
            var firstStable = await OpenAsync("stable", localOnly: true);
            Check(StableChannel.State(firstStable, cacheRoot, localOnly: true) == "pending" && firstStable.Sequence == lockedSeq,
                "Stable startup must publish a local edition before checking the channel");
            Check(server.Requests.Count == 0, "Offline boot must make 0 network requests");
            Check(offlineBoot.Sequence == lockedSeq, $"Starter sequence must equal locked {lockedSeq}, got {offlineBoot.Sequence}");
            Check(offlineBoot.Commit == lockedCommit, "Starter commit must match seed-lock.json");
            Check(offlineBoot.Identity == lockedInvSha, "Starter inventorySha256 must match seed-lock.json");
            Check(offlineBoot.Names.Count > 500 && offlineBoot.Ui.Count > 10000 && offlineBoot.Master.Count > 20, "Populated core dictionaries expected");
            Check(offlineBoot.ImageStore != null && offlineBoot.ImageStore.Catalog.Entries.Count > 100, "Populated image index expected");
            Console.WriteLine($"[PASS] 2. Offline boot exact lock verified (seq={offlineBoot.Sequence}, names={offlineBoot.Names.Count}, ui={offlineBoot.Ui.Count}, master={offlineBoot.Master.Count}, images={offlineBoot.ImageStore.Catalog.Entries.Count})");

            // 3. Single-variable starter seed tamper & recovery tests (P1-1, P2-2, P2-4)
            string koDir = Path.Combine(seedRoot, "ko");
            string editionPath = Path.Combine(koDir, "edition.json");
            string invPath = Path.Combine(koDir, "inventory.json");
            string uiPath = Path.Combine(koDir, "ui.json");
            byte[] origEdition = File.ReadAllBytes(editionPath);
            byte[] origInv = File.ReadAllBytes(invPath);
            byte[] origUi = File.ReadAllBytes(uiPath);

            // 3a. Same-length edition.json sequence tamper (lockedSeq -> lockedSeq+1) MUST be detected & recovered against embedded ZIP
            string tamperedEditionStr = Encoding.UTF8.GetString(origEdition).Replace($"\"sequence\":{lockedSeq}", $"\"sequence\":{lockedSeq + 1}");
            byte[] tamperedEditionBytes = Encoding.UTF8.GetBytes(tamperedEditionStr);
            Check(tamperedEditionBytes.Length == origEdition.Length && !tamperedEditionBytes.SequenceEqual(origEdition),
                "Test setup: tampered edition must keep exact length and differ from original");
            File.WriteAllBytes(editionPath, tamperedEditionBytes);
            using (var ms = new MemoryStream(embeddedSeedBytes, writable: false))
                Check(!StarterSeed.VerifyAgainstStream(seedRoot, ms), $"Tampered edition.json (seq {lockedSeq}->{lockedSeq + 1}) must fail verification");
            // Also verify old 16-hex seed directories are pruned while unrelated folders survive.
            string staleSeedDir = Path.Combine(userData, "seed", "0123456789abcdef");
            string keepCustomDir = Path.Combine(userData, "seed", "custom-keep");
            Directory.CreateDirectory(staleSeedDir);
            Directory.CreateDirectory(keepCustomDir);
            using (var ms = new MemoryStream(embeddedSeedBytes, writable: false))
                seedRoot = StarterSeed.ResolveFromStream(userData, ms);
            Check(File.ReadAllBytes(editionPath).SequenceEqual(origEdition), "StarterSeed must restore tampered edition.json");
            Check(!Directory.Exists(staleSeedDir) && Directory.Exists(keepCustomDir),
                "StarterSeed must prune stale 16-hex seed dirs while keeping non-seed dirs");

            // 3b. Coordinated on-disk tamper (edition + inventory + ui all rewritten consistently) MUST be detected & recovered
            JsonNode fakeUiNode = JsonNode.Parse(origUi)!;
            fakeUiNode["__coordinated_tamper__"] = "evil";
            byte[] fakeUiBytes = ToUtf8Bytes(fakeUiNode);
            JsonNode fakeInvNode = JsonNode.Parse(origInv)!;
            fakeInvNode["files"]!["ui.json"] = JsonSerializer.SerializeToNode(new { bytes = fakeUiBytes.Length, sha256 = EditionFormat.Hash(fakeUiBytes) });
            byte[] fakeInvBytes = ToUtf8Bytes(fakeInvNode);
            JsonNode fakePtrNode = JsonNode.Parse(origEdition)!;
            fakePtrNode["inventorySha256"] = EditionFormat.Hash(fakeInvBytes);
            byte[] fakePtrBytes = ToUtf8Bytes(fakePtrNode);
            File.WriteAllBytes(uiPath, fakeUiBytes);
            File.WriteAllBytes(invPath, fakeInvBytes);
            File.WriteAllBytes(editionPath, fakePtrBytes);
            using (var ms = new MemoryStream(embeddedSeedBytes, writable: false))
                Check(!StarterSeed.VerifyAgainstStream(seedRoot, ms), "Coordinated on-disk rewrite must fail verification against embedded ZIP");
            using (var ms = new MemoryStream(embeddedSeedBytes, writable: false))
                seedRoot = StarterSeed.ResolveFromStream(userData, ms);
            Check(File.ReadAllBytes(uiPath).SequenceEqual(origUi) && File.ReadAllBytes(editionPath).SequenceEqual(origEdition),
                "StarterSeed must recover coordinated on-disk tamper from embedded ZIP");

            // 3c. Single-variable corrupted embedded ZIP (all 6 files present, valid sizes, only 1 byte flipped in inventory.json)
            var allSix = ReadAllZipEntries(embeddedSeedBytes);
            byte[] flippedInv = (byte[])allSix["ko/inventory.json"].Clone();
            flippedInv[^1] ^= 0x20;
            var badInvMap = new Dictionary<string, byte[]>(allSix) { ["ko/inventory.json"] = flippedInv };
            ExpectInvalidData(() =>
            {
                using var ms = new MemoryStream(MakeZip(badInvMap), writable: false);
                StarterSeed.ResolveFromStream(Path.Combine(tempRoot, "bad-inv"), ms);
            }, "Single-byte flipped inventory.json in embedded ZIP must be rejected");

            // 3d. Duplicate entry in embedded ZIP rejected
            ExpectInvalidData(() =>
            {
                byte[] dupZip = MakeZipWithDuplicate(allSix, "ko/edition.json");
                using var ms = new MemoryStream(dupZip, writable: false);
                StarterSeed.ResolveFromStream(Path.Combine(tempRoot, "dup-zip"), ms);
            }, "Duplicate ZIP entry must be rejected");

            // 3e. Path traversal entry in embedded ZIP rejected
            ExpectInvalidData(() =>
            {
                var travMap = new Dictionary<string, byte[]>(allSix) { ["ko/../escape.txt"] = Encoding.UTF8.GetBytes("x") };
                using var ms = new MemoryStream(MakeZip(travMap), writable: false);
                StarterSeed.ResolveFromStream(Path.Combine(tempRoot, "trav-zip"), ms);
            }, "Path traversal entry in ZIP must be rejected");

            Console.WriteLine("[PASS] 3. Starter seed security & recovery verified (same-len edition tamper, coordinated rewrite, 1-byte inv flip, duplicate entry, path traversal)");

            // 4. Remote update integrity tests (E5) with SAME-LENGTH SHA-256 tamper
            string seedHash = lockedInvSha;
            long seedSeq = lockedSeq;
            JsonNode invNode = JsonNode.Parse(origInv)!;
            JsonNode ptrNode = JsonNode.Parse(origEdition)!;
            string channelUrl = MyPluginInfo.Channel + "/v1/ko.json";

            void Publish(long seq, string digest, string commitChar, string minRuntime = "1.0.9")
            {
                ptrNode["sequence"] = seq;
                ptrNode["sourceCommit"] = new string(commitChar[0], 40);
                ptrNode["minRuntime"] = minRuntime;
                ptrNode["inventorySha256"] = digest;
                server.Responses[channelUrl] = ToUtf8Bytes(ptrNode);
            }

            JsonNode modifiedUi = JsonNode.Parse(origUi)!;
            modifiedUi["__e5_test_key__"] = "검증성공";
            byte[] nextUiBytes = ToUtf8Bytes(modifiedUi);
            byte[] sameLenTamperedUi = (byte[])nextUiBytes.Clone();
            sameLenTamperedUi[sameLenTamperedUi.Length / 2] ^= 0x01; // exact same length, different SHA-256!
            Check(sameLenTamperedUi.Length == nextUiBytes.Length && EditionFormat.Hash(sameLenTamperedUi) != EditionFormat.Hash(nextUiBytes),
                "Test setup: tampered remote payload must keep identical byte length");

            invNode["files"]!["ui.json"] = JsonSerializer.SerializeToNode(new { bytes = nextUiBytes.Length, sha256 = EditionFormat.Hash(nextUiBytes) });
            byte[] nextInvRaw = ToUtf8Bytes(invNode);
            string nextHash = EditionFormat.Hash(nextInvRaw);
            string commitA = new string('a', 40);
            Publish(seedSeq + 1, nextHash, "a");
            server.Responses[MyPluginInfo.Channel + "/inventories/" + nextHash + ".json"] = nextInvRaw;
            server.Responses[MyPluginInfo.Origin + "/" + commitA + "/content/ko/ui.json"] = sameLenTamperedUi;

            var afterTamper = await OpenAsync("stable");
            Check(StableChannel.State(afterTamper, cacheRoot) == "deferred", "Expected deferred for afterTamper");
            Check(afterTamper.Sequence == seedSeq && afterTamper.Identity == seedHash && afterTamper.RetryUpdate,
                "Same-length tampered payload must be rejected by SHA-256 while preserving starter seed");

            server.Responses[MyPluginInfo.Origin + "/" + commitA + "/content/ko/ui.json"] = nextUiBytes;
            var upgraded = await OpenAsync("stable");
            Check(StableChannel.State(upgraded, cacheRoot) == "current", "Expected current for upgraded");
            Check(upgraded.Sequence == seedSeq + 1 && upgraded.Identity == nextHash && upgraded.Ui["__e5_test_key__"] == "검증성공",
                "Valid higher-sequence upgrade must succeed");

            server.Requests.Clear();
            var offlineAfterUpgrade = await OpenAsync("offline");
            Check(StableChannel.State(offlineAfterUpgrade, cacheRoot) == "local", "Expected local for offlineAfterUpgrade");
            Check(server.Requests.Count == 0 && offlineAfterUpgrade.Sequence == seedSeq + 1 && offlineAfterUpgrade.Identity == nextHash,
                "Offline mode must retain last-known-good upgraded edition");

            var upToDate = await OpenAsync("stable");
            Check(StableChannel.State(upToDate, cacheRoot) == "current", "Unchanged stable pointer is current");
            server.Responses.Remove(channelUrl);
            var unavailable = await OpenAsync("stable");
            Check(StableChannel.State(unavailable, cacheRoot) == "deferred" && unavailable.Identity == nextHash,
                "Unreachable channel must retain the active edition");
            Publish(seedSeq + 1, nextHash, "a", "1.0.8");
            var changedMinimum = await OpenAsync("stable");
            Check(StableChannel.State(changedMinimum, cacheRoot) == "deferred", "Same edition with conflicting minRuntime");

            Publish(seedSeq, seedHash, "b");
            var afterRollback = await OpenAsync("stable");
            Check(StableChannel.State(afterRollback, cacheRoot) == "deferred", "Expected deferred for afterRollback");
            Check(afterRollback.Sequence == seedSeq + 1 && afterRollback.Identity == nextHash, "Lower sequence rollback must be rejected");

            Publish(seedSeq + 1, seedHash, "b");
            var afterConflict = await OpenAsync("stable");
            Check(StableChannel.State(afterConflict, cacheRoot) == "deferred", "Expected deferred for afterConflict");
            Check(afterConflict.Sequence == seedSeq + 1 && afterConflict.Identity == nextHash, "Conflicting same-sequence edition must be rejected");

            Publish(seedSeq + 2, seedHash, "c", "99.0.0");
            var afterFutureRuntime = await OpenAsync("stable");
            Check(StableChannel.State(afterFutureRuntime, cacheRoot) == "deferred", "Expected deferred for afterFutureRuntime");
            Check(afterFutureRuntime.Sequence == seedSeq + 1 && afterFutureRuntime.Identity == nextHash, "Future minRuntime must be rejected");

            string activePointerPath = Path.Combine(cacheRoot, "ko", "stable", "active.json");
            Check(File.Exists(activePointerPath), "active.json must exist after remote upgrade");
            File.WriteAllText(activePointerPath, "{corrupt", Encoding.UTF8);
            var recoveredFromCorruptActive = await OpenAsync("offline");
            Check(recoveredFromCorruptActive.Sequence == seedSeq && recoveredFromCorruptActive.Identity == seedHash,
                "Corrupted active.json must safely fall back to verified starter seed");
            Console.WriteLine("[PASS] 4. E5 integrity suite verified (same-length SHA tamper, upgrade, rollback, conflict, minRuntime, corrupt-active fallback, CDN states)");

            // 5. Linked pure PC Services smoke checks
            var master = new MasterDataTranslator(offlineBoot.Master, new[] { "*" });
            Check(offlineBoot.Master.ContainsKey("slim_mLoadingTips"), "Expected slim_mLoadingTips table");
            int verifiedTips = 0;
            foreach (var (jp, ko) in offlineBoot.Master["slim_mLoadingTips"]["ml_title[]"])
            {
                Check(master.TryField("slim_mLoadingTips", "ml_title", jp, out string localized) &&
                      MasterDataTranslator.Normalize(localized) == MasterDataTranslator.Normalize(ko),
                    "MasterDataTranslator mismatch on loading tip title");
                verifiedTips++;
            }
            Check(verifiedTips > 0, "Expected verified loading tip titles");

            var edit = new DialogueEditSession(1f, 0.84f, ReadabilityMode.Auto, 60);
            edit.Set(false, 0.5f);
            Check(edit.IsDirty && Math.Abs(edit.Normal - 0.5f) < 0.001f, "DialogueEditSession dirty check");
            Check(GlossaryIndex.Label("가나다") == "가", "GlossaryIndex Korean initial syllable label");
            VerifySettingsFile(userData);
            Console.WriteLine($"[PASS] 5. Android atomic settings and linked PC pure Services verified (MasterDataTranslator tips={verifiedTips}, DialogueEditSession, GlossaryIndex)");

            // 6. Font charset coverage against starter seed core JSONs (incl. '뾱' and '푱')
            var charset = new HashSet<char>(File.ReadAllText(charsetPath, Encoding.UTF8));
            Check(charset.Contains('뾱') && charset.Contains('푱'), "Charset must contain newly added '뾱' and '푱'");
            var missingCore = new HashSet<char>();
            foreach (string rel in new[] { "names.json", "ui.json", "master.json" })
            {
                string content = File.ReadAllText(Path.Combine(koDir, rel), Encoding.UTF8);
                foreach (char ch in content)
                {
                    if ((ch >= 0xAC00 && ch <= 0xD7A3) || (ch >= 0x3131 && ch <= 0x318E))
                    {
                        if (!charset.Contains(ch)) missingCore.Add(ch);
                    }
                }
            }
            Check(missingCore.Count == 0, "Missing Korean glyphs in charset: " + string.Join(",", missingCore));
            Console.WriteLine($"[PASS] 6. Font charset & locked bundle hash verified (charset={charset.Count}, missing=0, includes 뾱/푱)");

            string interop = args.Length > 3 ? args[3] :
                Path.Combine(Path.GetDirectoryName(charsetPath), "..", "interop", "1.6.3");
            VerifyPatches(dllPath, Path.GetFullPath(interop));
            VerifyReceiptQueueAndSettingsCommit(Path.Combine(tempRoot, "txn_tests"));
            Console.WriteLine("ALL E5/P2 ANDROID TESTS PASSED.");
            return 0;
        }
        finally
        {
            foreach (var c in activeCaches)
                try { c.ImageStore?.Dispose(); } catch { }
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    private static void VerifySettingsFile(string userData)
    {
        string path = Path.Combine(userData, "settings.cfg");

        // P1-2: Malformed TOML must not throw via TryRead and must leave file untouched.
        string badToml = "NormalAlpha = 0,75\n";
        File.WriteAllText(path, badToml, Encoding.UTF8);
        Check(!SettingsFile.TryRead(path, out var emptyDoc, out var err) && !string.IsNullOrEmpty(err) &&
              File.ReadAllText(path, Encoding.UTF8) == badToml,
            "Malformed TOML must fail gracefully via TryRead without mutating file");

        // P1-3: Foreign TOML sections (e.g. [Translation]) must survive [GCCanvas] writes intact.
        string withForeignSection = "[Translation]\nEnabled = false\nLanguage = \"ko\"\nOtherKey = \"keep\"\n";
        File.WriteAllText(path, withForeignSection, Encoding.UTF8);
        Check(SettingsFile.TryRead(path, out var doc1, out _), "Valid TOML with foreign [Translation] must parse");
        Check(SettingsFile.ReadEntry(doc1, "Translation") == null, "Foreign [Translation] table must not be read as scalar entry");

        SettingsFile.WriteEntries(doc1, new (string, Tomlet.Models.TomlValue)[]
        {
            ("FrameRate", Tomlet.TomletMain.ValueFrom(120)),
            ("Translation", Tomlet.TomletMain.ValueFrom(true)),
            ("NormalAlpha", Tomlet.TomletMain.ValueFrom(0.75f)),
            ("TranslationCDN", Tomlet.TomletMain.ValueFrom("stable")),
            ("MasterDataTables", Tomlet.TomletMain.ValueFrom(new[] { "*" })),
        });
        SettingsFile.SaveAtomic(path, doc1);

        Check(SettingsFile.TryRead(path, out var saved, out _), "Saved settings must re-parse cleanly");
        Check(saved.ContainsKey("Translation") && saved.GetSubTable("Translation").GetString("OtherKey") == "keep" &&
              !saved.GetSubTable("Translation").GetBoolean("Enabled"),
            "Foreign [Translation] table and its keys must be preserved intact on save");
        Check(Tomlet.TomletMain.To<int>(SettingsFile.ReadEntry(saved, "FrameRate")!) == 120 &&
              Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(saved, "Translation")!) &&
              Math.Abs(Tomlet.TomletMain.To<float>(SettingsFile.ReadEntry(saved, "NormalAlpha")!) - 0.75f) < 0.001f &&
              Tomlet.TomletMain.To<string>(SettingsFile.ReadEntry(saved, "TranslationCDN")!) == "stable" &&
              Tomlet.TomletMain.To<string[]>(SettingsFile.ReadEntry(saved, "MasterDataTables")!).SequenceEqual(new[] { "*" }),
            "Dedicated [GCCanvas] section round trip failed");

        // On Windows deny delete-sharing on the real target. Elsewhere force
        // rename to fail by placing a directory at the destination.
        string blocked = OperatingSystem.IsWindows() ? path : Directory.CreateDirectory(path + ".blocked").FullName;
        byte[] original = File.ReadAllBytes(path);
        SettingsFile.WriteEntries(saved, new (string, Tomlet.Models.TomlValue)[] { ("FrameRate", Tomlet.TomletMain.ValueFrom(240)) });
        bool failed = false;
        using (OperatingSystem.IsWindows() ? File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null)
        {
            try { SettingsFile.SaveAtomic(blocked, saved); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed = true; }
        }
        Check(failed && File.ReadAllBytes(path).SequenceEqual(original) &&
              !Directory.EnumerateFiles(userData, "settings.cfg*.tmp").Any(),
            "Failed settings replacement must throw, keep original bytes and clean up staging");
        // F-001 regression: Two distinct malformed settings.cfg files saved in succession
        // through SettingsFile.CommitEntries must preserve BOTH originals under distinct backups,
        // and backup creation failure must abort replacement without overwriting settings.cfg.
        string corruptDir = Path.Combine(userData, "corrupt_recovery");
        Directory.CreateDirectory(corruptDir);
        string corruptCfg = Path.Combine(corruptDir, "settings.cfg");
        string bad1 = "NormalAlpha = 0,25\n# first malformed\n";
        File.WriteAllText(corruptCfg, bad1, Encoding.UTF8);
        string bak1 = SettingsFile.CommitEntries(corruptCfg,
            new (string, Tomlet.Models.TomlValue)[] { ("FrameRate", Tomlet.TomletMain.ValueFrom(60)) },
            out string err1);
        Check(bak1 != null && File.Exists(bak1) && File.ReadAllText(bak1, Encoding.UTF8) == bad1 && !string.IsNullOrEmpty(err1),
            "First malformed CommitEntries must preserve original in .corrupt.bak");
        Check(SettingsFile.TryRead(corruptCfg, out var rec1, out _) &&
              Tomlet.TomletMain.To<int>(SettingsFile.ReadEntry(rec1, "FrameRate")!) == 60,
            "First recovery must produce valid settings.cfg");

        string bad2 = "NormalAlpha = 0,99\n# second malformed\n";
        File.WriteAllText(corruptCfg, bad2, Encoding.UTF8);
        string bak2 = SettingsFile.CommitEntries(corruptCfg,
            new (string, Tomlet.Models.TomlValue)[] { ("FrameRate", Tomlet.TomletMain.ValueFrom(120)) },
            out string err2);
        Check(bak2 != null && bak2 != bak1 && File.Exists(bak2) &&
              File.ReadAllText(bak1, Encoding.UTF8) == bad1 &&
              File.ReadAllText(bak2, Encoding.UTF8) == bad2 && !string.IsNullOrEmpty(err2),
            "Second malformed CommitEntries must preserve BOTH malformed originals under distinct backups");
        Check(SettingsFile.TryRead(corruptCfg, out var rec2, out _) &&
              Tomlet.TomletMain.To<int>(SettingsFile.ReadEntry(rec2, "FrameRate")!) == 120,
            "Second recovery must produce valid settings.cfg");

        // Backup creation failure (exclusive lock on malformed settings.cfg on Windows)
        // must abort CommitEntries without replacing settings.cfg.
        string failDir = Path.Combine(userData, "corrupt_backup_fail");
        Directory.CreateDirectory(failDir);
        string failCfg = Path.Combine(failDir, "settings.cfg");
        string bad3 = "NormalAlpha = 0,55\n# locked malformed\n";
        File.WriteAllText(failCfg, bad3, Encoding.UTF8);
        bool backupFailed = false;
        using (OperatingSystem.IsWindows() ? File.Open(failCfg, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            if (OperatingSystem.IsWindows())
            {
                try
                {
                    SettingsFile.CommitEntries(failCfg,
                        new (string, Tomlet.Models.TomlValue)[] { ("FrameRate", Tomlet.TomletMain.ValueFrom(90)) },
                        out _);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { backupFailed = true; }
            }
            else
            {
                backupFailed = true;
            }
        }
        Check(backupFailed && File.ReadAllText(failCfg, Encoding.UTF8) == bad3,
            "Failed backup during CommitEntries must throw and leave malformed settings.cfg intact");
    }

    private static void VerifyReceiptQueueAndSettingsCommit(string workDir)
    {
        Directory.CreateDirectory(workDir);
        const string ver = "1.0.9";
        const string mod = "296c9f1c-e193-492b-bcea-8c89c78c8ad4";
        string P(string init, string cdn) => $"{ver}|{mod}|{init}|{cdn}";

        // 8a. F-CODEX-004 regression: superseded pending rejection MUST NOT consume
        // the replacement "current" payload's 3-attempt retry budget or delay its first send.
        {
            var q = new ReceiptQueue(ver, mod);
            var sent = new List<string>();
            string pending = P("ready", "pending");
            string current = P("ready", "current");
            int currentAttempts = 0;

            q.SetCdnState("pending");
            q.Initialized(true, 1000, payload => { sent.Add(payload); return true; }, _ => "queued|" + pending);
            Check(sent.Count == 1 && sent[0] == pending && q.QueuedPayload == pending, "Initial pending must be queued");

            // CDN settles to "current" while old pending is still queued; old pending then fails.
            q.SetCdnState("current");
            q.Tick(1100, payload => { sent.Add(payload); return true; }, queued => "retryable_failure|" + queued + "|binder-err");
            Check(q.QueuedPayload == null && q.Failures == 0 && q.Cooldown == 0,
                "Superseded pending failure must not charge failure count or cooldown to replacement current payload");

            // Replacement "current" gets its full 3 independent attempts: fail #1, fail #2, succeed #3.
            long t = 1200;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                q.Tick(t, payload => { sent.Add(payload); currentAttempts++; return true; }, queued => "queued|" + queued);
                Check(q.QueuedPayload == current && currentAttempts == attempt, $"Current attempt {attempt} must dispatch immediately");
                int captured = attempt;
                q.Tick(t + 50, _ => true, queued => captured < 3 ? $"retryable_failure|{queued}|transient-{captured}" : $"acknowledged|{queued}");
                if (attempt < 3)
                {
                    Check(q.Failures == attempt && q.Cooldown == ReceiptQueue.RetryCooldownFrames,
                        $"Current attempt {attempt} failure must record failure and cooldown");
                    for (int f = 0; f < ReceiptQueue.RetryCooldownFrames; f++)
                        q.Tick(t + 60 + f, _ => { throw new Exception("Should not send during cooldown"); }, _ => "");
                }
                t += 500;
            }
            Check(currentAttempts == 3 && q.AcknowledgedPayload == current && q.Failures == 0,
                "Replacement current payload must succeed on 3rd attempt after superseded pending rejection");
        }

        // 8b. F-CODEX-004 regression: superseded pending timeout MUST NOT consume
        // replacement "deferred" payload's 3-attempt retry budget or delay its first send.
        {
            var q = new ReceiptQueue(ver, mod);
            string pending = P("ready", "pending");
            string deferred = P("ready", "deferred");
            int deferredAttempts = 0;

            q.SetCdnState("pending");
            q.Initialized(true, 10_000, _ => true, _ => "queued|" + pending);
            q.SetCdnState("deferred");
            // Still within 15s timeout -> stay queued.
            q.Tick(24_999, _ => { throw new Exception("Should not send while queued"); }, queued => "queued|" + queued);
            Check(q.QueuedPayload == pending, "Pending must remain queued before 15s timeout");
            // At 15s timeout -> superseded failure ignored (failures=0, cooldown=0).
            q.Tick(25_000, _ => true, queued => "queued|" + queued);
            Check(q.QueuedPayload == null && q.Failures == 0 && q.Cooldown == 0,
                "Superseded pending timeout must not charge failure count or cooldown to deferred payload");

            // Replacement "deferred" gets 3 full attempts and succeeds on 3rd,
            // even if a late completion for the timed-out "pending" payload briefly appears.
            long t = 26_000;
            q.Tick(t, _ => { deferredAttempts++; return true; }, _ => "");
            q.Tick(t + 10, _ => true, _ => "acknowledged|" + pending); // late stale Java completion
            Check(q.QueuedPayload == deferred && q.Failures == 0 && q.Cooldown == 0,
                "Late stale completion for timed-out pending must not charge failure or cooldown to replacement deferred");
            q.Tick(t + 20, _ => true, queued => $"retryable_failure|{queued}|err-1");
            Check(q.Failures == 1 && q.Cooldown == ReceiptQueue.RetryCooldownFrames, "First real deferred failure counted");
            for (int f = 0; f < ReceiptQueue.RetryCooldownFrames; f++)
                q.Tick(t + 30 + f, _ => { throw new Exception("Unexpected send during cooldown"); }, _ => "");

            t += 1000;
            for (int attempt = 2; attempt <= 3; attempt++)
            {
                q.Tick(t, _ => { deferredAttempts++; return true; }, _ => "");
                int captured = attempt;
                q.Tick(t + 10, _ => true, queued => captured < 3 ? $"retryable_failure|{queued}|err-{captured}" : $"acknowledged|{queued}");
                if (attempt < 3)
                    for (int f = 0; f < ReceiptQueue.RetryCooldownFrames; f++)
                        q.Tick(t + 20 + f, _ => { throw new Exception("Unexpected send during cooldown"); }, _ => "");
                t += 1000;
            }
            Check(deferredAttempts == 3 && q.AcknowledgedPayload == deferred,
                "Replacement deferred payload must get 3 full attempts after superseded timeout and late stale completion");
        }

        // 8c. Retry exhaustion on unchanged payload stops retries; subsequent CDN transition resets budget.
        {
            var q = new ReceiptQueue(ver, mod);
            int sends = 0;
            q.SetCdnState("deferred");
            q.Initialized(true, 0, _ => { sends++; return false; }, _ => "");
            for (int r = 1; r < ReceiptQueue.MaxRetries; r++)
            {
                for (int f = 0; f < ReceiptQueue.RetryCooldownFrames; f++)
                    q.Tick(r * 1000 + f, _ => { sends++; return false; }, _ => "");
                q.Tick(r * 1000 + 500, _ => { sends++; return false; }, _ => "");
            }
            Check(sends == ReceiptQueue.MaxRetries && q.Failures == ReceiptQueue.MaxRetries,
                "Exactly MaxRetries attempts must execute before exhaustion");
            for (int f = 0; f < ReceiptQueue.RetryCooldownFrames + 5; f++)
                q.Tick(10_000 + f, _ => { sends++; return false; }, _ => "");
            Check(sends == ReceiptQueue.MaxRetries, "Exhausted unchanged payload must stop retrying");

            // CDN state transition to "current" resets budget and delivers cleanly.
            q.SetCdnState("current");
            q.Tick(20_000, _ => { sends++; return true; }, _ => "");
            q.Tick(20_050, _ => true, queued => "acknowledged|" + queued);
            Check(sends == ReceiptQueue.MaxRetries + 1 && q.AcknowledgedPayload == P("ready", "current"),
                "CDN transition after retry exhaustion must reset budget and acknowledge");
            q.Shutdown();
            Check(q.DesiredPayload == null && q.AcknowledgedPayload == null && q.Failures == 0,
                "Shutdown must clear all ReceiptQueue state");
        }

        // 8d. F-CODEX-002: DialogueSettingsCommitter transactional preview, full 6-field failed-save rollback,
        // retry commit, post-save callback exception safety, and disk-verified discard/reload.
        {
            string cfgPath = Path.Combine(workDir, "settings.cfg");
            var stored = new DialogueSettingsSnapshot(0.2f, 0.3f, true, true, 60, true);
            var edit = new DialogueEditSession(stored.Normal, stored.Cg, ReadabilityMode.Auto, stored.FrameRate, stored.Translation, false);
            edit.Set(false, 0.75f);
            edit.Set(true, 0.5f);
            edit.CycleReadability(); // Auto -> On
            edit.CycleReadability(); // On -> Off (changes BOTH AutoReadability and ModifyText: true -> false)
            edit.SetFrameRate(120);
            edit.SetTranslationEnabled(false);
            Check(edit.IsDirty && edit.Readability == ReadabilityMode.Off, "Modified DialogueEditSession must change all 6 fields");

            // Simulate persistence failure -> must rollback ALL 6 fields (including ModifyText=true) and keep edit dirty.
            bool errorSeen = false, finallySeen = false, savedSeen = false;
            bool okFail = DialogueSettingsCommitter.Commit(
                edit,
                () => stored,
                s => stored = s,
                () => throw new IOException("simulated disk error"),
                _ => savedSeen = true,
                _ => errorSeen = true,
                () => finallySeen = true);
            Check(!okFail && errorSeen && finallySeen && !savedSeen && edit.IsDirty &&
                  Math.Abs(stored.Normal - 0.2f) < 0.0001f && Math.Abs(stored.Cg - 0.3f) < 0.0001f &&
                  stored.ModifyText && stored.AutoReadability && stored.FrameRate == 60 && stored.Translation,
                "Failed DialogueSettingsCommitter must roll back all 6 fields and keep edit dirty");

            // Retry with real SettingsFile.CommitEntries -> must succeed, accept edit, and persist all 6 fields to disk.
            bool changeDefaultSeen = false;
            errorSeen = false; finallySeen = false;
            bool okPass = DialogueSettingsCommitter.Commit(
                edit,
                () => stored,
                s => stored = s,
                () => SettingsFile.CommitEntries(cfgPath, new (string, Tomlet.Models.TomlValue)[]
                {
                    ("NormalAlpha", Tomlet.TomletMain.ValueFrom(stored.Normal)),
                    ("CgModeAlpha", Tomlet.TomletMain.ValueFrom(stored.Cg)),
                    ("ModifyText", Tomlet.TomletMain.ValueFrom(stored.ModifyText)),
                    ("AutoReadability", Tomlet.TomletMain.ValueFrom(stored.AutoReadability)),
                    ("FrameRate", Tomlet.TomletMain.ValueFrom(stored.FrameRate)),
                    ("Translation", Tomlet.TomletMain.ValueFrom(stored.Translation)),
                }, out _),
                changed => { savedSeen = true; changeDefaultSeen = changed; },
                _ => errorSeen = true,
                () => finallySeen = true);
            Check(okPass && savedSeen && changeDefaultSeen && !errorSeen && finallySeen && !edit.IsDirty &&
                  Math.Abs(stored.Normal - 0.75f) < 0.0001f && Math.Abs(stored.Cg - 0.5f) < 0.0001f &&
                  !stored.ModifyText && !stored.AutoReadability && stored.FrameRate == 120 && !stored.Translation &&
                  SettingsFile.TryRead(cfgPath, out var persisted, out _) &&
                  Math.Abs(Tomlet.TomletMain.To<float>(SettingsFile.ReadEntry(persisted, "NormalAlpha")!) - 0.75f) < 0.0001f &&
                  Math.Abs(Tomlet.TomletMain.To<float>(SettingsFile.ReadEntry(persisted, "CgModeAlpha")!) - 0.5f) < 0.0001f &&
                  !Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(persisted, "ModifyText")!) &&
                  !Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(persisted, "AutoReadability")!) &&
                  Tomlet.TomletMain.To<int>(SettingsFile.ReadEntry(persisted, "FrameRate")!) == 120 &&
                  !Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(persisted, "Translation")!),
                "Retry DialogueSettingsCommitter must persist all 6 fields atomically and clear dirty flag");

            // Post-save callback exception MUST NOT roll back already-persisted in-memory state.
            edit.SetFrameRate(240);
            errorSeen = false; finallySeen = false;
            bool okCallbackThrow = DialogueSettingsCommitter.Commit(
                edit,
                () => stored,
                s => stored = s,
                () => SettingsFile.CommitEntries(cfgPath, new (string, Tomlet.Models.TomlValue)[]
                {
                    ("NormalAlpha", Tomlet.TomletMain.ValueFrom(stored.Normal)),
                    ("CgModeAlpha", Tomlet.TomletMain.ValueFrom(stored.Cg)),
                    ("ModifyText", Tomlet.TomletMain.ValueFrom(stored.ModifyText)),
                    ("AutoReadability", Tomlet.TomletMain.ValueFrom(stored.AutoReadability)),
                    ("FrameRate", Tomlet.TomletMain.ValueFrom(stored.FrameRate)),
                    ("Translation", Tomlet.TomletMain.ValueFrom(stored.Translation)),
                }, out _),
                _ => throw new InvalidOperationException("simulated post-save toast failure"),
                _ => errorSeen = true,
                () => finallySeen = true);
            Check(okCallbackThrow && !errorSeen && finallySeen && !edit.IsDirty && stored.FrameRate == 240 &&
                  SettingsFile.TryRead(cfgPath, out var afterCb, out _) &&
                  Tomlet.TomletMain.To<int>(SettingsFile.ReadEntry(afterCb, "FrameRate")!) == 240,
                "Post-save callback failure must keep persisted disk & in-memory values consistent");

            // Subsequent edit + Discard/Reload from persisted disk values must restore all 6 fields.
            edit.Set(false, 0.1f);
            edit.Set(true, 0.9f);
            edit.CycleReadability(); // Off -> Auto
            edit.SetFrameRate(30);
            edit.SetTranslationEnabled(true);
            Check(edit.IsDirty, "Unsaved preview changes must mark dirty");
            Check(SettingsFile.TryRead(cfgPath, out var disk, out _), "Disk settings must parse cleanly");
            var diskMode = Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(disk, "AutoReadability")!)
                ? ReadabilityMode.Auto
                : Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(disk, "ModifyText")!) ? ReadabilityMode.On : ReadabilityMode.Off;
            edit.Reload(
                Tomlet.TomletMain.To<float>(SettingsFile.ReadEntry(disk, "NormalAlpha")!),
                Tomlet.TomletMain.To<float>(SettingsFile.ReadEntry(disk, "CgModeAlpha")!),
                diskMode,
                Tomlet.TomletMain.To<int>(SettingsFile.ReadEntry(disk, "FrameRate")!),
                Tomlet.TomletMain.To<bool>(SettingsFile.ReadEntry(disk, "Translation")!),
                false);
            Check(!edit.IsDirty &&
                  Math.Abs(edit.Normal - 0.75f) < 0.0001f && Math.Abs(edit.Cg - 0.5f) < 0.0001f &&
                  edit.Readability == ReadabilityMode.Off && edit.FrameRate == 240 && !edit.TranslationEnabled,
                "Discard/Reload from disk must restore all 6 persisted settings");
        }

        Console.WriteLine("[PASS] 8. ReceiptQueue (F-CODEX-004 superseded rejection/timeout/late-Java, exhaustion, reset) & DialogueSettingsCommitter (F-CODEX-002 6-field rollback/retry/post-save-safe/discard) verified");
    }

    private static void VerifyPatches(string dllPath, string interop)
    {
        const string harmony = "HarmonyLib.HarmonyPatch";
        string[] required =
        {
            "SignaturePatch", "TranslationPatch", "UiPatch", "ChoicePatch", "GlossaryPatch", "ImagePatch",
            "TextConfigPatch", "MessageRevealerPatch", "TypedItemPatch", "SkillDescriptionPatch",
            "UltimateDescriptionPatch", "SkillArgumentPatch", "VisualPatch", "TextStylePatch",
            "CgMessageLayoutPatch", "EnhancePatch", "FrameBudgetPatch", "SettingsUiPatch",
            "ElementLabelPatch", "MasterBindings", "PatchManager", "BattleTimingPatch", "RawTrace", "BattlePanel"
        };
        using var resolver = new Cecil.DefaultAssemblyResolver();
        // The MethodType enum in custom attributes comes from the loader's 0Harmony.
        string lemonDir = Environment.GetEnvironmentVariable("LEMON_NET6_DIR");
        if (string.IsNullOrWhiteSpace(lemonDir))
        {
            string depRoot = Environment.GetEnvironmentVariable("GC_ANDROID_DEPENDENCY_ROOT");
            if (!string.IsNullOrWhiteSpace(depRoot))
                lemonDir = Path.Combine(depRoot, "_shared", "tools", "LemonLoader-v0.7.4-android.4", "assets", "LemonLoader", "runtime", "loader", "net6");
        }
        if (!string.IsNullOrWhiteSpace(lemonDir) && Directory.Exists(lemonDir))
            resolver.AddSearchDirectory(lemonDir);
        resolver.AddSearchDirectory(AppContext.BaseDirectory);
        string defaultLemon = @"D:\A90_ROOT\_shared\tools\LemonLoader-v0.7.4-android.4\assets\LemonLoader\runtime\loader\net6";
        if (Directory.Exists(defaultLemon))
            resolver.AddSearchDirectory(defaultLemon);
        using var mod = Cecil.ModuleDefinition.ReadModule(dllPath, new Cecil.ReaderParameters { AssemblyResolver = resolver });
        var types = mod.GetTypes().ToArray();
        foreach (string name in required)
            Check(mod.GetType("GCCanvas.Patches." + name) != null, "Missing patch type " + name);
        string[] excluded = { "SmokePatch", "WindowTitleNative", "WindowTitleService", "HotkeyAndQolController",
            "CgZoomController", "CleanScreenshotController", "CgDragGesture", "ScreenCapture" };
        foreach (var type in types.Cast<Cecil.TypeReference>().Concat(mod.GetTypeReferences()))
            Check(!excluded.Contains(type.Name), "Excluded type: " + type.FullName);
        Check(mod.ModuleReferences.Count == 0,
            "Unexpected native P/Invoke module references: " + string.Join(", ", mod.ModuleReferences.Select(r => r.Name)));
        Check(!mod.AssemblyReferences.Any(a => a.Name.Contains("IMGUI", StringComparison.OrdinalIgnoreCase)),
            "Unexpected IMGUI assembly reference");
        Check(!mod.GetTypeReferences().Any(t => t.FullName is "UnityEngine.GUI" or "UnityEngine.GUIStyle" or "UnityEngine.GUILayout"),
            "Unexpected IMGUI type reference");

        var modules = new Dictionary<string, Cecil.ModuleDefinition>();
        var targets = new HashSet<string>();
        // Keep the production surface pinned independently of the opt-in observers.
        var observers = new HashSet<string>(StringComparer.Ordinal)
        {
            "BattleSystem.UpdateSystem", "BattleSystem.BeginBattle", "BattleSystem.OnDestroy",
            "BattleSystem.NextTurnChange", "BattleCommandFlow.OnStartConduct",
            "BattleCommandFlow.OnStartCommand", "BattleCommandFlow/StandbyState.Enter",
            "BattleCommandFlow/ConductEndState.Enter", "BattleSetting.SetPause",
            "UI.BottomView.ChangeMode", "UI.BottomView.OnConductStart",
            "Object.UseCase.UnitMoveState.Enter", "Object.UseCase.UnitDamageState.Enter",
            "Object.UseCase.UnitDeadState.Enter", "Command.Processor.SkillAttack.SkillAttackCalculator.CalculateImpl",
            "SkillWidget.CutInMoviePlayer.PlayAsync", "SkillWidget.CutInMoviePlayer.OnFinishedPlaying",
            "SkillWidget.CutInMoviePlayer.Skip"
        };
        int declarations = 0, observed = 0;
        try
        {
            foreach (var type in types)
            {
                foreach (var marker in type.CustomAttributes.Where(a => a.AttributeType.FullName == harmony))
                    Check(marker.ConstructorArguments.Count == 0, "Unexpected class-level target: " + type.FullName);
                foreach (var patch in type.Methods)
                foreach (var attr in patch.CustomAttributes.Where(a => a.AttributeType.FullName == harmony))
                {
                    var args = attr.ConstructorArguments;
                    Check(args.Count is 2 or 3 && args[0].Value is Cecil.TypeReference && args[1].Value is string,
                        "Unsupported Harmony declaration " + patch.FullName);
                    var reference = (Cecil.TypeReference)args[0].Value;
                    string assembly = reference.Scope.Name;
                    if (!modules.TryGetValue(assembly, out var module))
                    {
                        string path = Path.Combine(interop, assembly + ".dll");
                        Check(File.Exists(path), "Missing R18 interop: " + path);
                        modules.Add(assembly, module = Cecil.ModuleDefinition.ReadModule(path));
                    }
                    var owner = module.GetType(reference.FullName);
                    Check(owner != null, "Missing R18 type: " + reference.FullName);
                    string name = (string)args[1].Value;
                    string[] signature = null;
                    if (args.Count == 3)
                    {
                        if (args[2].Type.FullName == "System.Type[]")
                            signature = ((Cecil.CustomAttributeArgument[])args[2].Value)
                                .Select(a => ((Cecil.TypeReference)a.Value).FullName).ToArray();
                        else
                        {
                            Check(args[2].Type.FullName == "HarmonyLib.MethodType", "Unknown selector on " + patch);
                            name = (Convert.ToInt32(args[2].Value) switch
                            {
                                1 => "get_", 2 => "set_", _ => throw new Exception("Unknown accessor on " + patch)
                            }) + name;
                        }
                    }
                    var matches = owner.Methods.Where(m => m.Name == name &&
                        (signature == null || m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(signature))).ToArray();
                    Check(matches.Length == 1, $"R18 {owner.FullName}.{name}: {matches.Length} matches for {patch}");
                    VerifyBindings(patch, matches[0]);
                    if (type.FullName == "GCCanvas.Patches.BattleTimingPatch")
                    {
                        const string prefix = "Il2CppGc.Battle.";
                        string key = owner.FullName + "." + name;
                        Check(key.StartsWith(prefix, StringComparison.Ordinal) && observers.Remove(key.Substring(prefix.Length)),
                            "Unexpected or duplicate battle observer: " + key);
                        Check(patch.IsStatic && patch.ReturnType.FullName == "System.Void" && patch.Parameters.Count == 0 &&
                            patch.CustomAttributes.Any(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPrefix"),
                            "Observer must be a parameterless void prefix: " + patch.FullName);
                        observed++;
                        continue;
                    }
                    targets.Add(matches[0].FullName);
                    declarations++;
                }
            }
        }
        finally { foreach (var module in modules.Values) module.Dispose(); }

        Check(observed == 18 && observers.Count == 0, "Missing battle observers: " + string.Join(", ", observers));
        Check(declarations == 82 && targets.Count == 68, $"Unexpected patch set: {declarations} attributes, {targets.Count} targets (expected 82 / 68)");
        Console.WriteLine($"[PASS] 7. P2 patch types={required.Length}, SmokePatch absent, Harmony declarations={declarations}, R18 {new DirectoryInfo(interop).Name} unique targets={targets.Count}, optional observers={observed}, unresolved=0");
    }

    private static void VerifyBindings(Cecil.MethodDefinition patch, Cecil.MethodDefinition target)
    {
        static string TypeName(Cecil.TypeReference type) =>
            (type is Cecil.ByReferenceType byRef ? byRef.ElementType : type)?.FullName;

        foreach (var p in patch.Parameters)
        {
            if (p.Name == "__originalMethod")
            {
                Check(patch.DeclaringType.FullName == "GCCanvas.Patches.RawTrace" &&
                      p.ParameterType.FullName == "System.Reflection.MethodBase" &&
                      target.DeclaringType.FullName == "UnityEngine.UI.Graphic" &&
                      target.Name is "OnDisable" or "OnDestroy",
                      "Unexpected original-method injection: " + patch.FullName);
                continue;
            }
            if (p.Name is "__state" or "__exception") continue;
            Cecil.TypeReference original;
            if (p.Name == "__instance") original = target.IsStatic ? null : target.DeclaringType;
            else if (p.Name == "__result") original = target.ReturnType;
            else if (p.Name.StartsWith("__", StringComparison.Ordinal) && int.TryParse(p.Name[2..], out int index))
                original = target.Parameters.ElementAtOrDefault(index)?.ParameterType;
            else original = target.Parameters.SingleOrDefault(arg => arg.Name == p.Name)?.ParameterType;
            Check(TypeName(original) == TypeName(p.ParameterType),
                $"R18 binding mismatch {patch.FullName} parameter {p.Name} -> {target.FullName}");
        }
    }

    private static void ExpectInvalidData(Action action, string failureMessage)
    {
        try
        {
            action();
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new Exception("FAIL: " + failureMessage);
    }

    private static byte[] ExtractResourceBytes(PEReader pe, MetadataReader mr, string name)
    {
        var dir = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        var section = pe.GetSectionData(dir.RelativeVirtualAddress);
        foreach (ManifestResourceHandle h in mr.ManifestResources)
        {
            ManifestResource r = mr.GetManifestResource(h);
            if (mr.GetString(r.Name) != name) continue;
            Check(r.Implementation.IsNil, "External resource: " + name);
            var reader = section.GetReader((int)r.Offset, section.Length - (int)r.Offset);
            int len = reader.ReadInt32();
            return reader.ReadBytes(len);
        }
        throw new FileNotFoundException("Resource not found in PE: " + name);
    }

    private static Dictionary<string, byte[]> ReadAllZipEntries(byte[] zipBytes)
    {
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using var ms = new MemoryStream(zipBytes, writable: false);
        using var z = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var e in z.Entries)
        {
            using var s = e.Open();
            using var buf = new MemoryStream();
            s.CopyTo(buf);
            map[e.FullName] = buf.ToArray();
        }
        return map;
    }

    private static byte[] MakeZip(Dictionary<string, byte[]> files)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var kv in files)
            {
                var entry = z.CreateEntry(kv.Key);
                using var s = entry.Open();
                s.Write(kv.Value, 0, kv.Value.Length);
            }
        }
        return ms.ToArray();
    }

    private static byte[] MakeZipWithDuplicate(Dictionary<string, byte[]> files, string duplicateKey)
    {
        using var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var kv in files)
            {
                var entry = z.CreateEntry(kv.Key);
                using var s = entry.Open();
                s.Write(kv.Value, 0, kv.Value.Length);
            }
            var dup = z.CreateEntry(duplicateKey);
            using var ds = dup.Open();
            ds.Write(files[duplicateKey], 0, files[duplicateKey].Length);
        }
        return ms.ToArray();
    }

    private sealed class MockHandler : HttpMessageHandler
    {
        public readonly List<string> Requests = new();
        public readonly Dictionary<string, byte[]> Responses = new(StringComparer.Ordinal);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            if (Responses.TryGetValue(url, out byte[] payload))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload)
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
