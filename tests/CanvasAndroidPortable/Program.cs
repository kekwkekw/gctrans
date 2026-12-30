using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GCCanvas;
using GCCanvas.Patches;
using GCCanvas.Services;

namespace CanvasAndroidPortableTests;

// Portable CI checks for GCCanvas.Android pure C# modules without proprietary
// game interop or LemonLoader binaries.
internal static class Program
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL: " + message);
    }

    private static async Task<int> Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: CanvasAndroidPortable <product.json> <seed-lock.json>");
            return 2;
        }

        string productPath = Path.GetFullPath(args[0]);
        string lockPath = Path.GetFullPath(args[1]);
        var product = JsonNode.Parse(File.ReadAllText(productPath, Encoding.UTF8))!;
        var seedLock = JsonNode.Parse(File.ReadAllText(lockPath, Encoding.UTF8))!;

        // 1. PC & Android version parity + seed-lock schema/compatibility checks
        string pcVersion = product["version"]!.GetValue<string>();
        Check(ModInfo.Version == pcVersion,
            $"Runtime receipt version ({ModInfo.Version}) != product.json ({pcVersion})");
        Check(MyPluginInfo.PLUGIN_VERSION == pcVersion,
            $"Android MyPluginInfo.PLUGIN_VERSION ({MyPluginInfo.PLUGIN_VERSION}) != product.json ({pcVersion})");
        Check(MyPluginInfo.Build == pcVersion + "-android",
            $"Android MyPluginInfo.Build ({MyPluginInfo.Build}) expected {pcVersion}-android");
        Check(seedLock["schema"]!.GetValue<int>() == 1 && seedLock["locale"]!.GetValue<string>() == "ko",
            "seed-lock schema/locale invalid");
        Check(seedLock["sequence"]!.GetValue<long>() > 0, "seed-lock sequence must be positive");
        Check(Regex.IsMatch(seedLock["sourceCommit"]!.GetValue<string>(), "^[0-9a-f]{40}$"), "seed-lock sourceCommit invalid");
        Check(Regex.IsMatch(seedLock["inventorySha256"]!.GetValue<string>(), "^[0-9a-f]{64}$"), "seed-lock inventorySha256 invalid");
        Check(Regex.IsMatch(seedLock["zipSha256"]!.GetValue<string>(), "^[0-9a-f]{64}$"), "seed-lock zipSha256 invalid");
        Check(Regex.IsMatch(seedLock["fontSha256"]!.GetValue<string>(), "^[0-9a-f]{64}$"), "seed-lock fontSha256 invalid");
        Version minRt = Version.Parse(seedLock["minRuntime"]!.GetValue<string>());
        Check(minRt <= Version.Parse(MyPluginInfo.PLUGIN_VERSION),
            $"seed-lock minRuntime ({minRt}) exceeds Android runtime ({MyPluginInfo.PLUGIN_VERSION})");
        Console.WriteLine($"[PASS] 1. Android/PC version parity ({pcVersion}) & seed-lock.json (seq={seedLock["sequence"]}) verified");

        // 2. StarterSeed extraction, tamper/traversal rejection, and old seed GC
        string tempRoot = Path.Combine(Path.GetTempPath(), "gc-android-portable-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            byte[] namesBytes = Encoding.UTF8.GetBytes("{\"名前\":\"이름\"}");
            byte[] uiBytes = Encoding.UTF8.GetBytes("{\"閉じる\":\"닫기\"}");
            byte[] masterBytes = Encoding.UTF8.GetBytes("{\"mItems\":{\"ml_name[]\":{\"銀貨\":\"은화\"}}}");
            byte[] imgIndexBytes = Encoding.UTF8.GetBytes("{\"schema\":\"gc-images-v2\",\"entries\":[],\"prefetch\":[]}");
            string imgIndexRel = "image-indexes/" + EditionFormat.Hash(imgIndexBytes) + ".json";
            var invObj = new
            {
                schema = 1,
                locale = "ko",
                imageIndex = imgIndexRel,
                files = new Dictionary<string, object>
                {
                    ["names.json"] = new { bytes = namesBytes.Length, sha256 = EditionFormat.Hash(namesBytes) },
                    ["ui.json"] = new { bytes = uiBytes.Length, sha256 = EditionFormat.Hash(uiBytes) },
                    ["master.json"] = new { bytes = masterBytes.Length, sha256 = EditionFormat.Hash(masterBytes) },
                    [imgIndexRel] = new { bytes = imgIndexBytes.Length, sha256 = EditionFormat.Hash(imgIndexBytes) }
                }
            };
            byte[] invBytes = JsonSerializer.SerializeToUtf8Bytes(invObj);
            byte[] edBytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schema = 1,
                locale = "ko",
                sequence = 15,
                sourceCommit = new string('a', 40),
                inventorySha256 = EditionFormat.Hash(invBytes),
                minRuntime = pcVersion
            });
            byte[] seedZip = MakeZip(new Dictionary<string, byte[]>
            {
                ["ko/edition.json"] = edBytes,
                ["ko/inventory.json"] = invBytes,
                ["ko/names.json"] = namesBytes,
                ["ko/ui.json"] = uiBytes,
                ["ko/master.json"] = masterBytes,
                ["ko/" + imgIndexRel] = imgIndexBytes
            });

            string staleSeed = Path.Combine(tempRoot, "seed", "0123456789abcdef");
            string manualKeep = Path.Combine(tempRoot, "seed", "custom-backup");
            Directory.CreateDirectory(staleSeed);
            File.WriteAllText(Path.Combine(staleSeed, "old.txt"), "stale");
            Directory.CreateDirectory(manualKeep);

            string resolved = StarterSeed.ResolveFromStream(tempRoot, new MemoryStream(seedZip));
            Check(Directory.Exists(resolved), "Seed extracted");
            Check(!Directory.Exists(staleSeed), "Stale 16-hex seed directory was not pruned");
            Check(Directory.Exists(manualKeep), "Non-hex directory must not be touched by seed GC");

            // Traversal entry rejected
            byte[] evilZip = MakeZip(new Dictionary<string, byte[]>
            {
                ["ko/../evil.txt"] = Encoding.UTF8.GetBytes("bad")
            });
            bool rejected = false;
            try { StarterSeed.ResolveFromStream(tempRoot, new MemoryStream(evilZip)); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Traversal seed entry must be rejected");
            string child = Path.Combine(tempRoot, "seed");
            var inspected = new List<string>();
            StarterSeed.EnsureNoReparsePointAlongPath(tempRoot, resolved, path =>
            {
                inspected.Add(path);
                return path == tempRoot;
            });
            Check(inspected.Count == 2 && inspected[0] == child && inspected[1] == resolved, "Only children of the linked anchor are inspected");
            foreach (string target in new[] { resolved, Path.Combine(tempRoot, "..", "outside") })
            {
                rejected = false;
                try { StarterSeed.EnsureNoReparsePointAlongPath(tempRoot, target, path => path == child); }
                catch (InvalidDataException) { rejected = true; }
                Check(rejected, "Child reparse point or escape accepted: " + target);
            }
            Console.WriteLine("[PASS] 2. StarterSeed integrity, traversal defense, and old seed GC verified");

            string activeDex = Path.Combine(tempRoot, "gccanvas-receipt-0123456789ABCDEF.dex");
            string oldDex = Path.Combine(tempRoot, "gccanvas-receipt-fedcba9876543210.dex");
            string otherDex = Path.Combine(tempRoot, "gccanvas-receipt-custom.dex");
            File.WriteAllText(activeDex, "active");
            File.WriteAllText(oldDex, "stale");
            File.WriteAllText(otherDex, "custom");
            File.SetAttributes(oldDex, FileAttributes.ReadOnly);
            ReceiptBridge.PruneOldDexFiles(tempRoot, Path.GetFileName(activeDex));
            Check(!File.Exists(oldDex) && File.ReadAllText(activeDex) == "active" && File.Exists(otherDex), "DEX pruning");
            Console.WriteLine("[PASS] ReceiptBridge stale DEX pruning verified");

            FrameRateTests.Run();
            // 3. StableChannel + TranslationCache minRuntime state
            var mock = new MockHandler();
            mock.Responses[MyPluginInfo.Channel + "/v1/ko.json"] = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schema = 1,
                locale = "ko",
                sequence = 99,
                sourceCommit = new string('b', 40),
                inventorySha256 = EditionFormat.Hash(invBytes),
                minRuntime = "99.0.0"
            });
            using var client = new HttpClient(mock);
            string cacheRoot = Path.Combine(tempRoot, "cache", "v1");
            var cache = new TranslationCache("stable", resolved, "ko", client, cacheRoot);
            await cache.PrepareStartupAsync(default, localOnly: false);
            Check(cache.RequiredRuntime == new Version(99, 0, 0), "RequiredRuntime must report 99.0.0");
            Check(StableChannel.State(cache, cacheRoot, localOnly: false) == "deferred", "Newer minRuntime must remain deferred");
            Check(!StableChannel.ShouldRetry("deferred", cache), "Runtime update should not schedule polling");
            mock.Responses.Clear();
            await cache.PrepareStartupAsync(default, localOnly: false);
            Check(cache.RetryUpdate && StableChannel.ShouldRetry(StableChannel.State(cache, cacheRoot), cache),
                "An unavailable channel should still retry");
            Check(!StableChannel.ShouldRetry("current", cache), "No retry for a settled channel");
            const string pointer = MyPluginInfo.Channel + "/v1/ko.json";
            const string edge = "https://objects.githubusercontent.com/example/ko.json";
            mock.Responses[edge] = edBytes;
            foreach (int status in new[] { 301, 302, 307, 308 })
            {
                mock.Redirects[pointer] = (status, edge);
                await cache.PrepareStartupAsync(default);
                Check(StableChannel.State(cache, cacheRoot) == "current" && !cache.RetryUpdate,
                    $"Verified pointer via {status} must settle");
            }
            mock.Redirects[edge] = (302, "next");
            const string next = "https://objects.githubusercontent.com/example/next";
            mock.Responses[next] = edBytes;
            await cache.PrepareStartupAsync(default);
            Check(StableChannel.State(cache, cacheRoot) == "current", "Two hops including a relative redirect");
            mock.Redirects[next] = (301, edge);
            await cache.PrepareStartupAsync(default);
            Check(cache.RetryUpdate && StableChannel.State(cache, cacheRoot) == "deferred", "Reject a third hop");
            mock.Redirects.Clear();
            foreach (string bad in new[] { "https://example.org/ko.json", "http://objects.githubusercontent.com/ko.json" })
            {
                mock.Redirects[pointer] = (302, bad);
                mock.Responses[bad] = edBytes;
                await cache.PrepareStartupAsync(default);
                Check(cache.RetryUpdate && StableChannel.State(cache, cacheRoot) == "deferred", "Reject unsafe redirect");
            }
            mock.Redirects[pointer] = (302, edge);
            var stale = JsonNode.Parse(edBytes);
            stale["sequence"] = 14;
            mock.Responses[edge] = JsonSerializer.SerializeToUtf8Bytes(stale);
            await cache.PrepareStartupAsync(default);
            Check(cache.Sequence == 15 && cache.SelectedRemotePointer == null && !cache.RetryUpdate &&
                StableChannel.State(cache, cacheRoot) == "deferred", "A redirected stale pointer cannot settle");
            mock.Responses[edge] = new byte[4097];
            await cache.PrepareStartupAsync(default);
            Check(cache.RetryUpdate && StableChannel.State(cache, cacheRoot) == "deferred", "Redirect keeps size limit");
            mock.Responses[edge] = edBytes;
            await cache.PrepareStartupAsync(default);
            Check(StableChannel.State(cache, cacheRoot) == "current", "Recovery after bad response");
            await cache.PrepareStartupAsync(default, localOnly: true);
            Check(cache.SelectedRemotePointer == null && StableChannel.State(cache, cacheRoot, true) == "pending",
                "A new local pass cannot reuse a successful remote check");
            Console.WriteLine("[PASS] 3. StableChannel and TranslationCache minRuntime handling verified");

            // 4. ReceiptQueue & DialogueSettingsCommitter
            var q = new ReceiptQueue(pcVersion, "mod-1");
            string lastSent = null;
            q.Initialized(true, 1000, p => { lastSent = p; return true; }, _ => "queued|" + lastSent);
            Check(q.QueuedPayload == $"{pcVersion}|mod-1|ready|pending", "Receipt queued");
            q.Tick(1500, _ => true, _ => "acknowledged|" + lastSent);
            Check(q.AcknowledgedPayload == lastSent, "Receipt acknowledged");

            var edit = new DialogueEditSession(0.2f, 0.3f, ReadabilityMode.Auto, 60, true, false);
            edit.SetFrameRate(240);
            var stored = new DialogueSettingsSnapshot(0.2f, 0.3f, true, true, 60, true);
            bool saved = DialogueSettingsCommitter.Commit(
                edit,
                () => stored,
                s => stored = s,
                () => throw new IOException("simulated disk failure"),
                null,
                null,
                null);
            Check(!saved && stored.FrameRate == 60 && edit.IsDirty, "Committer rollback on IOException");
            Console.WriteLine("[PASS] 4. ReceiptQueue & DialogueSettingsCommitter verified");

            // 5. Shared UiTextLookup & TextConfigMatcher 240 FPS timing
            var matcher = new TextConfigMatcher();
            matcher.Observe(1000, "本日あと{0}回", "오늘 {0}회 남음", "k");
            Check(matcher.Match(1100, "本日あと3回")?.Key == "k", "Matcher must survive 100ms (24 frames @ 240 FPS)");
            Check(matcher.Match(1151, "本日あと3回") == null, "Matcher must expire after 150ms");
            var emptyUi = new Dictionary<string, string>();
            Check(UiTextLookup.TryTranslate(emptyUi,
                "ゲームをプレイするために必要なデータの\nダウンロードを開始します。\n【512 MB】\n", out var dlKo) &&
                dlKo.Contains("【512 MB】"), "Android download confirmation translation");
            Console.WriteLine("[PASS] 5. Shared TextConfigMatcher 240 FPS timing & UiTextLookup verified");
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }

        CheckRareGetLines(Path.Combine(Path.GetDirectoryName(productPath)!, "..", "..", "translations", "ko", "master.json"));
        Console.WriteLine("PASS GCCanvas.Android portable CI checks");
        return 0;
    }

    private static void CheckRareGetLines(string masterPath)
    {
        var master = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(
            File.ReadAllBytes(masterPath))!;
        var real = new MasterDataTranslator(master, ["mLayers"]);
        var messages = master["mLayers"]["ml_rare_get_message[]"];
        Check(messages.Count == 228, $"Expected 228 rare messages, found {messages.Count}");
        Check(messages.ContainsKey("夜は妖怪の世界だよ\n一緒に冒険に行かないかい？"), "Missing adventure message");
        Check(messages.ContainsKey("もし、わたしがひな人形なら\n館長に隣にいてほしいな"), "Missing doll message");
        int lines = 0;
        foreach (var (jp, ko) in messages)
        {
            var jpLines = jp.Replace("\r\n", "\n").Trim().Split('\n');
            var koLines = ko.Replace("\r\n", "\n").Trim().Split('\n');
            for (int i = 0; i < jpLines.Length; i++)
            {
                string expected = i < koLines.Length ? koLines[i] : "";
                Check(real.TryRareGetLine(i, jpLines[i], jpLines, out var actual) && actual == expected,
                    $"Rare message {jp}, slot {i}: {actual} != {expected}");
                lines++;
            }
        }

        var synthetic = new Dictionary<string, Dictionary<string, Dictionary<string, string>>>
        {
            ["mLayers"] = new()
            {
                ["ml_rare_get_message[]"] = new()
                {
                    ["共通\n甲"] = "첫째\n가",
                    ["共通\n乙"] = "둘째\n나",
                    ["単独\r\n末尾"] = "한 줄"
                }
            }
        };
        var mapper = new MasterDataTranslator(synthetic, ["mLayers"]);
        Check(mapper.TryRareGetLine(0, "共通", ["共通", "甲"], out var first) && first == "첫째",
            "First complete rare message");
        Check(mapper.TryRareGetLine(0, "共通", ["共通", "乙", null], out var second) && second == "둘째",
            "Second complete rare message");
        foreach (string sibling in new string[] { null, "" })
        {
            Check(!mapper.TryRareGetLine(0, "共通", ["共通", sibling], out _), "Ambiguous rare line");
            Check(mapper.TryRareGetLine(0, "単独", ["単独", sibling], out var unique) && unique == "한 줄",
                "Unique rare line during assignment");
        }
        Check(mapper.TryRareGetLine(1, "末尾", ["単独", "末尾"], out var blank) && blank == "",
            "Short Korean rare message");
        Check(mapper.TryRareGetLine(1, "末尾", null, out var fallback) && fallback == "",
            "Short Korean rare message without context");
        Check(!new MasterDataTranslator(synthetic, []).TryRareGetLine(0, "単独", ["単独", "末尾"], out _),
            "Disabled mLayers");
        Console.WriteLine($"[PASS] 6. {messages.Count} rare messages, {lines} slots, context, conflicts, mid-loop and blank lines");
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

    private sealed class MockHandler : HttpMessageHandler
    {
        public readonly Dictionary<string, byte[]> Responses = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (int Code, string Location)> Redirects = new(StringComparer.Ordinal);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (Redirects.TryGetValue(url, out var redirect))
            {
                var response = new HttpResponseMessage((HttpStatusCode)redirect.Code);
                response.Headers.Location = new Uri(redirect.Location, UriKind.RelativeOrAbsolute);
                return Task.FromResult(response);
            }
            return Task.FromResult(Responses.TryGetValue(url, out byte[] payload)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
