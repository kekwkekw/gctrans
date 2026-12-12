using GCCanvas;
using GCCanvas.Services;

internal static class LiveChannel
{
    internal static async Task Verify(string root)
    {
        var expected = EditionFormat.Parse(File.ReadAllBytes(Path.Combine(root,"ko","edition.json")),true);
        var temp = Directory.CreateTempSubdirectory("canvas-live-");
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var token = timeout.Token;
            var cache = Path.Combine(temp.FullName, "cache");
            var blank = Path.Combine(temp.FullName, "empty");
            var id = Path.GetFileNameWithoutExtension(Directory.EnumerateFiles(
                Path.Combine(root,"ko","novels"),"*.json").Order().First());
            foreach (var mode in new[] { "stable", "offline" })
            {
                var current = new TranslationCache(mode, blank, "ko", http, cache);
                await current.PrepareStartupAsync(token);
                using var images = current.ImageStore;
                if (current.RetryUpdate || current.Sequence != expected.Sequence ||
                    current.Commit != expected.Commit || current.Identity != expected.Digest)
                    throw new InvalidDataException("Channel differs from release");
                var story = await current.LoadAsync("novels",id,token);
                images.SetEnabled(true);
                var row = images.Entries.OrderBy(x => x.Key, StringComparer.Ordinal).First();
                if (story.Count == 0 || !row.Value.Matches(await images.GetAsync(row.Key,token)))
                    throw new InvalidDataException("Lazy payload");
                Console.WriteLine($"PASS {mode} #{current.Sequence} {current.Identity} UI={current.Ui.Count} " +
                    $"names={current.Names.Count} master={current.Master.Count} novel={id} image={row.Key}");
            }
        }
        finally { temp.Delete(true); }
    }
}
