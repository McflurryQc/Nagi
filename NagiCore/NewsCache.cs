using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    internal sealed class NewsCache
    {
        private static readonly TimeSpan Fresh = TimeSpan.FromHours(24);
        private readonly string folder;
        private readonly Func<DateTime> utcNow;
        private readonly Dictionary<int, Answer> answers = new Dictionary<int, Answer>();

        public NewsCache(string folder, Func<DateTime> utcNow)
        {
            this.folder = folder;
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        }

        public bool TryGet(int appId, out NewsRead read, out bool fresh)
        {
            lock (answers)
            {
                if (!answers.TryGetValue(appId, out var answer))
                {
                    answer = Load(appId);
                    if (answer != null) answers[appId] = answer;
                }
                read = answer?.Read;
                fresh = read != null && utcNow().ToUniversalTime() - answer.SavedAt < Fresh;
                return read != null;
            }
        }

        public void Keep(int appId, NewsRead read)
        {
            var savedAt = utcNow().ToUniversalTime();
            lock (answers) answers[appId] = new Answer(savedAt, read);
            if (folder == null) return;

            try
            {
                Directory.CreateDirectory(folder);
                var path = PathFor(appId);
                var part = path + ".part";
                var entry = new Entry { SavedAt = savedAt, Posts = read.Posts.Select(post => new SavedPost(post)).ToArray() };
                File.WriteAllText(part, Serializer().Serialize(entry));
                if (File.Exists(path)) File.Replace(part, path, null);
                else File.Move(part, path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                NagiLog.Info($"Steam news: cache for {appId} could not be saved ({e.GetType().Name})");
            }
        }

        private Answer Load(int appId)
        {
            if (folder == null) return default;
            try
            {
                var path = PathFor(appId);
                if (!File.Exists(path)) return default;
                var entry = Serializer().Deserialize<Entry>(File.ReadAllText(path));
                if (entry?.Posts == null || entry.SavedAt == default ||
                    entry.Posts.Any(post => post?.Blocks == null || post.Date == default
                        || string.IsNullOrWhiteSpace(post.Title) || post.Blocks.Any(block => block == null)))
                    return default;

                var posts = entry.Posts.Select(post => post.ToPost()).ToArray();
                return new Answer(entry.SavedAt.ToUniversalTime(), new NewsRead(posts.Length == 0 ? NewsState.Empty : NewsState.Posts, posts));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException
                || e is InvalidOperationException || e is FormatException || e is OverflowException)
            {
                NagiLog.Info($"Steam news: cache for {appId} could not be read ({e.GetType().Name})");
                return default;
            }
        }

        private string PathFor(int appId) => Path.Combine(folder, appId.ToString(CultureInfo.InvariantCulture) + ".json");

        private static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private sealed class Answer
        {
            public Answer(DateTime savedAt, NewsRead read)
            {
                SavedAt = savedAt;
                Read = read;
            }

            public DateTime SavedAt { get; }
            public NewsRead Read { get; }
        }

        public sealed class Entry
        {
            public DateTime SavedAt { get; set; }
            public SavedPost[] Posts { get; set; }
        }

        public sealed class SavedPost
        {
            public SavedPost() { }

            public SavedPost(NewsPost post)
            {
                Id = post.Id;
                Title = post.Title;
                Url = post.Url;
                Date = post.Date;
                Kind = post.Kind;
                Blocks = post.Blocks.Select(block => new SavedBlock { Kind = block.Kind, Text = block.Text, PictureUrl = block.PictureUrl }).ToArray();
                PictureUrl = post.PictureUrl;
                Summary = post.Summary;
                HeaderUrl = post.HeaderUrl;
            }

            public string Id { get; set; }
            public string Title { get; set; }
            public string Url { get; set; }
            public DateTime Date { get; set; }
            public NewsKind Kind { get; set; }
            public SavedBlock[] Blocks { get; set; }
            public string PictureUrl { get; set; }
            public string Summary { get; set; }
            public string HeaderUrl { get; set; }

            public NewsPost ToPost() => new NewsPost(Id, Title, Url, Date.ToLocalTime(), Kind,
                Blocks.Select(block => new NewsBlock(block.Kind, block.Text, block.PictureUrl)).ToArray(), PictureUrl, Summary, HeaderUrl);
        }

        public sealed class SavedBlock
        {
            public NewsBlockKind Kind { get; set; }
            public string Text { get; set; }
            public string PictureUrl { get; set; }
        }
    }
}
