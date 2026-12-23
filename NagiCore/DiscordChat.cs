using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;
using static Nagi.Core.DiscordAccess;

namespace Nagi.Core
{
    public readonly struct DiscordEmbed
    {
        private readonly Func<string, BitmapImage> portrait;

        internal DiscordEmbed(object embed, Func<string, BitmapImage> portrait, string previewUrl, bool gif)
        {
            Author = Text(embed, "AuthorName").Trim();
            if (Author == "") Author = Text(embed, "Provider").Trim();
            Title = Text(embed, "Title").Trim();
            Description = Text(embed, "Description").Trim();
            var color = Text(embed, "Color");
            Accent = color.Length == 7 && color[0] == '#' && color.Skip(1).All(Uri.IsHexDigit) ? color : null;
            Icon = DiscordScreen.PortraitUrl(Text(embed, "AuthorIconUrl"));
            this.portrait = portrait;
            PreviewUrl = previewUrl;
            IsGif = gif || Regex.IsMatch(previewUrl ?? "", @"\.gif(\?|$)", RegexOptions.IgnoreCase);
        }

        public bool HasText => Author != "" || Title != "" || Description != "";
        public string PreviewUrl { get; }
        public bool IsGif { get; }
        public bool HasPreview => PreviewUrl != null || IsGif;
        public string Author { get; }
        public string Title { get; }
        public string Description { get; }
        public string Accent { get; }
        public string Icon { get; }
        public BitmapImage Picture => Icon == null ? null : portrait(Icon);
    }

    public sealed partial class DiscordScreen
    {
        private string draft = "", restored = "";
        private bool editing, uncertain;
        public string Draft { get => draft; private set => Set(ref draft, value); }
        public bool Editing { get => editing; private set => Set(ref editing, value); }
        internal bool Writable => target != null && !uncertain && bridge.CanCompose(target, restored);

        private static string PreviewUrl(string url, bool animated = false)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                !uri.IsDefaultPort || uri.UserInfo != "") return null;
            var proxy = Regex.IsMatch(uri.Host, @"^images-ext-[0-9]+\.discordapp\.net$") &&
                uri.AbsolutePath.StartsWith("/external/", StringComparison.Ordinal);
            if (!proxy && uri.Host != "cdn.discordapp.com" && uri.Host != "media.discordapp.net" &&
                uri.Host != "media.tenor.com" && !Regex.IsMatch(uri.Host, @"^media[0-9]*\.giphy\.com$")) return null;
            if (uri.AbsolutePath.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)) return url;
            if (!animated)
                return Regex.IsMatch(uri.AbsolutePath, @"\.(jpe?g|png|webp)$", RegexOptions.IgnoreCase) ? url : null;
            // The bridge's animated image style needs an animation hint on proxied GIF previews.
            if (proxy && !Regex.IsMatch(uri.Query, @"[?&]animated=true(&|$)"))
                return new UriBuilder(uri) { Query = (uri.Query.Length > 1 ? uri.Query.Substring(1) + "&" : "") + "animated=true" }.Uri.AbsoluteUri;
            return url;
        }

        private DiscordEmbed[] MessageEmbeds(object message, out bool hasFiles)
        {
            hasFiles = false;
            var embeds = Read(message, "Embeds") as ICollection;
            var files = Read(message, "Attachments") as ICollection;
            if ((embeds?.Count ?? 0) + (files?.Count ?? 0) == 0) return Array.Empty<DiscordEmbed>();
            var cards = new List<DiscordEmbed>();
            foreach (var embed in embeds ?? Array.Empty<object>())
            {
                // DiscordBridge may fill the description or GIF preview after the message first appears.
                ObserveRow(embed);
                var gif = Flag(embed, "Gifv") || Text(embed, "MediaKind") == "Gif";
                var preview = PreviewUrl(Text(embed, "ImageUrl"), gif)
                    ?? PreviewUrl(Text(embed, "ThumbnailUrl"), gif)
                    ?? PreviewUrl(Text(embed, "Url"));
                var card = new DiscordEmbed(embed, Portrait, preview, gif);
                if (card.HasText || card.HasPreview) cards.Add(card);
            }
            foreach (var file in files ?? Array.Empty<object>())
            {
                ObserveRow(file);
                var preview = PreviewUrl(Text(file, "Url"));
                if (preview == null) hasFiles = true;
                else if (!cards.Any(c => c.PreviewUrl == preview))
                    cards.Add(new DiscordEmbed(null, Portrait, preview, false));
            }
            return cards.ToArray();
        }

        private IEnumerable<DiscordItem> Conversation()
        {
            if (room != null)
            {
                foreach (var entry in Preview()) yield return entry;
                yield break;
            }
            if (target == null) yield break;
            if (false.Equals(Read(bridge.Root, "HistoryDone")))
                yield return Item("older", Words.Say("NagiCoreTextOlder"), () => Command("msgs.older"));
            var count = 0;
            var channel = target.Substring(target.LastIndexOf('/') + 1);
            foreach (var message in bridge.Rows("Messages"))
            {
                var source = Text(message, "ChannelId");
                if (Numeric(channel) && source != "" && source != channel) continue;
                var author = Text(message, "Author");
                var time = Text(message, "TimeText");
                if (time == "") time = Text(message, "Time");
                ObserveRow(message);
                var embeds = MessageEmbeds(message, out var hasFiles);
                var body = Text(message, "Text");
                if (string.IsNullOrWhiteSpace(body)) body = "";
                if (body == "" && embeds.Length == 0 || hasFiles)
                    body = (body + "  " + Words.Say("NagiCoreTextDiscordMedia")).Trim();
                var id = Text(message, "Id");
                var item = Item("msg/" + (id == "" ? count.ToString() : id),
                    string.Join(" · ", new[] { author, time }.Where(t => t != "")), null, body);
                item.Embeds = embeds;
                yield return item;
                count++;
            }
            if (count == 0) yield return Item("empty", Words.Say("NagiCoreTextDiscordEmpty"), null);
            if (bridge.Flag("CallsHere"))
                yield return Item("call", Words.Say("NagiCoreTextDiscordCall"), () => VoiceAction("voice.call"));
            if (Writable)
            {
                yield return Item("edit", Words.Say(Draft == "" ? "NagiCoreTextWriteAMessage" : "NagiCoreTextDiscordDraft"), BeginEdit, Draft);
                if (!string.IsNullOrWhiteSpace(Draft) && Draft.Count(c => !char.IsLowSurrogate(c)) <= bridge.Limit) yield return Item("send", Words.Say("NagiCoreTextSend"), Send);
            }
            else
            {
                var hint = !bridge.Flag("CanSend") || !bridge.Flag("CanType") ? "NagiCoreTextDiscordReadOnly" : "NagiCoreTextDiscordConflict";
                var reason = bridge.Text("ComposerHint");
                yield return Item("blocked", Words.Say(uncertain ? "NagiCoreTextDiscordCheck" : hint), null,
                    reason.Contains(" ") ? reason : null);
            }
        }

        private void ClearConversation()
        {
            Editing = false;
            Recent = null;
            recentTitle = null;
            room = target = null;
            Draft = restored = "";
            uncertain = false;
            Details.Clear();
        }

        private void BeginEdit()
        {
            if (!Writable || pending || editing || editText == null) return;
            var version = generation;
            var destination = target;
            string typed;
            Editing = true;
            Changed?.Invoke();
            try
            {
                typed = editText(Words.Say("NagiCoreTextDiscordPrompt", Title, bridge.Limit),
                    Words.Say("NagiCoreTextWriteAMessage"), Draft);
            }
            finally
            {
                Editing = false;
                Changed?.Invoke();
            }
            if (typed == null || version != generation || destination != target || session != bridge.Session || !Writable) return;
            var tooLong = typed.Count(c => !char.IsLowSurrogate(c)) > bridge.Limit;
            notice = tooLong ? Words.Say("NagiCoreTextDiscordTooLong", bridge.Limit) : null;
            Draft = typed;
            positions[2] = int.MaxValue;
            Refresh();
        }

        private async void Send()
        {
            if (!Writable || pending || editing || string.IsNullOrWhiteSpace(Draft)) return;
            var version = ++generation;
            var sent = draft;
            notice = null;
            pending = true;
            Loading = Words.Say("NagiCoreTextDiscordSending");
            Notify(nameof(Subtitle));
            Notify(nameof(Notice));
            var result = await bridge.Execute("msg.send", session, target, sent, restored);
            if (version != generation) return;
            pending = false;
            Loading = null;
            if (session != bridge.Session) { OnBridge(this, null); return; }
            if (bridge.Text("OpenConversation") != target)
            {
                ClearConversation();
                pane = 1;
                notice = Words.Say("NagiCoreTextDiscordChanged");
            }
            else if (result == DiscordResult.Ok)
            {
                Draft = restored = "";
                notice = null;
            }
            else
            {
                uncertain = result == DiscordResult.Unknown;
                restored = bridge.Text("ComposeText") == sent ? sent : "";
                notice = Words.Say(uncertain ? "NagiCoreTextDiscordCheck" : "NagiCoreTextDiscordFailed");
            }
            Refresh();
        }
    }
}
