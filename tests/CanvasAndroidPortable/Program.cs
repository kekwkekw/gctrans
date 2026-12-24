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
            Console.WriteLine("[PASS] 2. StarterSeed integrity, traversal defense, and old seed GC verified");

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
            using var channel = new StableChannel(mock);
            using var client = new HttpClient(channel);
            string cacheRoot = Path.Combine(tempRoot, "cache", "v1");
            channel.BeginCheck();
            var cache = new TranslationCache("stable", resolved, "ko", client, cacheRoot);
            await cache.PrepareStartupAsync(default, localOnly: false);
            Check(cache.RequiredRuntime == new Version(99, 0, 0), "RequiredRuntime must report 99.0.0");
            Check(channel.State(cache, cacheRoot, localOnly: false) == "deferred", "Newer minRuntime must remain deferred");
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

        Console.WriteLine("PASS GCCanvas.Android portable CI checks");
        return 0;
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
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string url = request.RequestUri!.AbsoluteUri;
            return Task.FromResult(Responses.TryGetValue(url, out byte[] payload)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
