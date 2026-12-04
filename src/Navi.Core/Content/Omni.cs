using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Navi.Core.Content
{
    /// <summary>
    /// What Omni brings to the front (Android's host/OmniContent.kt, 96f3733: <c>POST /api/v1/omni</c>, MCP
    /// <c>navi_omni</c>): a video of the library (its details, and for a series the episode to show) or a music item with
    /// whether to play it. The service resolves it and hands it to the UI as one JSON text (command "omni", argument
    /// "omni": a process boundary, so ids and the item's fields, never objects); the UI's page of route
    /// <see cref="Navigation.Routes.Omni"/> presents it.
    /// </summary>
    public abstract class OmniContent
    {
        OmniContent() { }

        /// <summary>A movie, series or episode of the library ([ItemId] its details), [EpisodeId] the episode a series shows (null: none).</summary>
        public sealed class Video : OmniContent
        {
            public string ItemId { get; }
            public string EpisodeId { get; }
            public string Title { get; }
            public Video(string itemId, string episodeId, string title) { ItemId = itemId ?? ""; EpisodeId = episodeId; Title = title ?? ""; }
        }

        /// <summary>A music item of service [ServiceId]; [Play]: the music player opens and plays it.</summary>
        public sealed class Audio : OmniContent
        {
            public string ServiceId { get; }
            public MusicItem Item { get; }
            public bool Play { get; }
            public Audio(string serviceId, MusicItem item, bool play) { ServiceId = serviceId ?? ""; Item = item; Play = play; }

            /// <summary>The item as the music pages take it (its service among the ready ones), or null when that service is gone.</summary>
            public MusicEntry Entry()
            {
                var s = MusicRepo.Services().FirstOrDefault(x => x.Id == ServiceId);
                return s == null ? null : MusicRepo.Entry(s, Item);
            }
        }

        /// <summary>The content as the UI's argument (JSON).</summary>
        public string ToJson()
        {
            Dictionary<string, object> o;
            switch (this)
            {
                case Video v:
                    o = new Dictionary<string, object> { ["kind"] = "video", ["item"] = v.ItemId, ["title"] = v.Title };
                    if (v.EpisodeId != null) o["episode"] = v.EpisodeId;
                    break;
                case Audio a:
                    var i = a.Item;
                    var item = new Dictionary<string, object>
                    {
                        ["id"] = i.Id, ["title"] = i.Title, ["subtitle"] = i.Subtitle, ["uri"] = i.Uri, ["kind"] = i.Kind.ToString(),
                        ["durationMs"] = i.DurationMs, ["tracksHidden"] = i.TracksHidden,
                    };
                    void Opt(string k, string v) { if (v != null) item[k] = v; }
                    Opt("image", i.ImageUrl); Opt("context", i.ContextUri); Opt("detail", i.Detail); Opt("artist", i.ArtistUri); Opt("large", i.LargeImageUrl);
                    o = new Dictionary<string, object> { ["kind"] = "audio", ["service"] = a.ServiceId, ["play"] = a.Play, ["item"] = item };
                    break;
                default:
                    throw new InvalidOperationException("unknown content");
            }
            return Json.Write(o);
        }

        /// <summary>The content of the UI's argument [json]; null when it is none (missing, not JSON, an unknown kind).</summary>
        public static OmniContent Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            Dictionary<string, object> o;
            try { o = Json.Parse(json) as Dictionary<string, object>; }
            catch (FormatException) { return null; }
            if (o == null) return null;
            switch (o.Str("kind"))
            {
                case "video":
                    var id = o.Str("item");
                    return id.Length == 0 ? null : new Video(id, o.StrOrNull("episode"), o.Str("title"));
                case "audio":
                    var i = o.Obj("item");
                    if (i == null || o.Str("service").Length == 0) return null;
                    Enum.TryParse(i.Str("kind"), out MusicKind kind);
                    var item = new MusicItem(i.Str("id"), i.Str("title"), i.Str("subtitle"), i.StrOrNull("image"), i.Str("uri"), i.StrOrNull("context"),
                        kind, i.Long("durationMs"), i.StrOrNull("detail"), i.StrOrNull("artist"), i.StrOrNull("large"), i.Bool("tracksHidden"));
                    return new Audio(o.Str("service"), item, o.Bool("play"));
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// Omni between the service and the UI (Android's MainActivity.showOmni and its one pending request): the UI keeps the
    /// newest content until its page takes it (<see cref="Take"/>). <see cref="PageAvailable"/> says whether this Navi has
    /// the page: both processes read it (one package, one build), so the API answers 503 instead of pretending.
    /// </summary>
    public static class Omni
    {
        /// <summary>
        /// Whether the UI has the page of route <see cref="Navigation.Routes.Omni"/> (the Omni page sets this to true where it
        /// is added to the UI's pages). Until then the API's Omni shows nothing (503; play still plays).
        /// </summary>
        public static readonly bool PageAvailable = false;

        /// <summary>The API's and the UI's answer while the page is not there (503).</summary>
        public const string Unavailable = "Omni is not available in this Navi yet.";

        static OmniContent pending;

        /// <summary>The content the page shows next (a newer request replaces one not taken yet). UI thread.</summary>
        public static OmniContent Pending { get => pending; set => pending = value; }

        /// <summary>The pending content, taken (the page presents it once). UI thread.</summary>
        public static OmniContent Take()
        {
            var c = pending;
            pending = null;
            return c;
        }
    }
}
