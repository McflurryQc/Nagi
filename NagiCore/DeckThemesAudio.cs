using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    internal enum SoundPackOrder { MostDownloaded, Updated, Name }

    internal sealed class DeckThemesPack
    {
        internal DeckThemesPack(Guid id, string name, string author, Guid blob = default)
        {
            Id = id;
            Name = name;
            Author = author;
            Blob = blob;
        }

        public Guid Id { get; }
        public string Name { get; }
        public string Author { get; }
        public Guid Blob { get; }
        public string SoundPackId => "deckthemes:" + Id.ToString("D");
    }

    internal sealed class DeckThemesAudio
    {
        internal const int PageSize = 12;
        private static readonly Uri Endpoint = new Uri("https://api.deckthemes.com/");
        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(25),
            MaxResponseContentBufferSize = 32 * 1024 * 1024
        };

        internal static IReadOnlyList<DeckThemesPack> ConsolePacks { get; } = new[]
        {
            ConsolePack("3228beea-7c1d-4c1c-9906-5da170b49443", "PS4", "Midnight"),
            ConsolePack("c9e78ffc-c400-403f-b438-b72fe04b9b5a", "PS5", "theamanproject"),
            ConsolePack("28c07fe6-6ead-44b1-8c31-2372cfffcb60", "Switch", "EMERALD0874"),
            ConsolePack("12b04b34-00c1-4600-8e71-eb0a77f47962", "Switch 2", "Star"),
            ConsolePack("a8a38b38-2e81-4cd2-8b43-259a32bfd766", "Xbox 360", "calencyr"),
            ConsolePack("f24584d8-3967-4b8a-87c5-79d712aa4e15", "Xbox One", "Dreamersouls")
        };

        public async Task<Page> Browse(string search, SoundPackOrder order, int page, CancellationToken token)
        {
            var sort = order == SoundPackOrder.Updated ? "Last Updated" :
                order == SoundPackOrder.Name ? "Alphabetical (A to Z)" : "Most Downloaded";
            var route = FormattableString.Invariant($"themes?filters=AUDIO.Audio&order={Uri.EscapeDataString(sort)}&page={page}&perPage={PageSize}");
            if (!string.IsNullOrWhiteSpace(search)) route += "&search=" + Uri.EscapeDataString(search);
            return ParsePage(await GetJson(route, token).ConfigureAwait(false), page);
        }

        internal static Page ParsePage(string json, int page)
        {
            var response = Read<PageResponse>(json);
            if (response?.Items == null || response.Total < 0) throw new InvalidDataException("The audio catalog response is incomplete.");
            var packs = response.Items.Select(ToPack).Where(p => p != null)
                .GroupBy(p => p.Id).Select(group => group.First()).ToArray();
            return new Page(packs, (long)page * PageSize < response.Total);
        }

        public async Task<byte[]> Download(DeckThemesPack pack, CancellationToken token)
        {
            var blob = pack.Blob;
            if (blob == Guid.Empty)
            {
                var metadata = ToPack(Read<PackResponse>(await GetJson("themes/" + pack.Id, token).ConfigureAwait(false)));
                if (metadata == null || metadata.Id != pack.Id) throw new InvalidDataException("The audio pack is unavailable.");
                blob = metadata.Blob;
            }

            using (var response = await Http.GetAsync(new Uri(Endpoint, "blobs/" + blob), token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }

        // The unfiltered catalog lists the console packs first, so later pages leave them out.
        internal static IReadOnlyList<DeckThemesPack> Arrange(IReadOnlyList<DeckThemesPack> online, int page, bool unfiltered)
        {
            if (!unfiltered) return online;
            var others = online.Where(pack => ConsolePacks.All(featured => featured.Id != pack.Id));
            if (page != 1) return others.ToArray();
            return ConsolePacks.Select(featured => online.FirstOrDefault(pack => pack.Id == featured.Id) ?? featured)
                .Concat(others).ToArray();
        }

        internal static string SelectionId(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored)) return SoundPacks.DefaultId;
            var id = stored.ToLowerInvariant();
            return ConsolePacks.FirstOrDefault(p => "bundled:" + p.Name.ToLowerInvariant() == id)?.SoundPackId ?? id;
        }

        private static DeckThemesPack ConsolePack(string id, string name, string author) => new DeckThemesPack(Guid.Parse(id), name, author);

        private static DeckThemesPack ToPack(PackResponse item)
        {
            if (item == null || !string.Equals(item.Type, "Audio", StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParse(item.Id, out var id) || id == Guid.Empty || !Guid.TryParse(item.Download?.Id, out var blob) ||
                blob == Guid.Empty || !string.Equals(item.Download.BlobType, "Zip", StringComparison.OrdinalIgnoreCase)) return null;
            var featured = ConsolePacks.FirstOrDefault(p => p.Id == id);
            var name = featured?.Name ?? Text(item.DisplayName, Text(item.Name));
            if (string.IsNullOrWhiteSpace(name)) return null;
            return new DeckThemesPack(id, name, Text(item.SpecifiedAuthor, Text(item.Author?.Username, featured?.Author)), blob);
        }

        private static string Text(string value, string fallback = "")
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            var line = new string(value.Where(c => !char.IsControl(c)).Take(120).ToArray()).Trim();
            return line.Length > 0 ? line : fallback;
        }

        private static async Task<string> GetJson(string route, CancellationToken token)
        {
            using (var response = await Http.GetAsync(new Uri(Endpoint, route), token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        private static T Read<T>(string json)
        {
            try { return new JavaScriptSerializer { MaxJsonLength = 1024 * 1024, RecursionLimit = 24 }.Deserialize<T>(json); }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                throw new InvalidDataException("DeckThemes returned an invalid response.", e);
            }
        }

        internal sealed class Page
        {
            internal Page(IReadOnlyList<DeckThemesPack> packs, bool hasMore)
            {
                Packs = packs;
                HasMore = hasMore;
            }

            public IReadOnlyList<DeckThemesPack> Packs { get; }
            public bool HasMore { get; }
        }

        private sealed class PageResponse
        {
            public int Total { get; set; }
            public PackResponse[] Items { get; set; }
        }

        private sealed class PackResponse
        {
            public string Id { get; set; }
            public string Name { get; set; }
            public string DisplayName { get; set; }
            public string Type { get; set; }
            public string SpecifiedAuthor { get; set; }
            public AuthorResponse Author { get; set; }
            public BlobResponse Download { get; set; }
        }

        private sealed class AuthorResponse
        {
            public string Username { get; set; }
        }

        private sealed class BlobResponse
        {
            public string Id { get; set; }
            public string BlobType { get; set; }
        }
    }
}
