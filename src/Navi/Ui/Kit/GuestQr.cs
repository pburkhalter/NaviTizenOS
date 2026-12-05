using System;
using System.IO;
using System.Text;
using Navi.Core;
using Navi.Core.Api;
using Navi.Core.Net;

namespace Navi.Kit
{
    /// <summary>
    /// The guests' Wi-Fi as a QR card (Musik's „Gäste“ in every design; Android's QrView over GuestWifi.qrText): the text
    /// must fit one code (<see cref="Fits"/>), and the card is a PNG in the cache folder made on a worker, named `qr_…` so
    /// the developer server's /file never serves it, by a salted hash so the name says nothing about the password inside.
    /// </summary>
    static class GuestQr
    {
        /// <summary>The QR encoder's limit (version 6, level M, byte mode: 106 bytes).</summary>
        const int MaxBytes = 106;

        /// <summary>[text] (GuestWifi.QrText) fits one code.</summary>
        public static bool Fits(string text) => text != null && Encoding.UTF8.GetByteCount(text) <= MaxBytes;

        /// <summary>Worker: the card of [text] at [px]² as a file (older cards go); DALi caches pictures by path.</summary>
        public static string File(string text, int px) => QrCards.File("wifi", text, px);
    }

    /// <summary>
    /// A QR card (white, whole pixels per module) as a PNG in the cache folder, made on a worker: named `qr_&lt;kind&gt;_…` so
    /// the developer server's /file never serves it, by a salted hash so the name says nothing about what it carries (a
    /// Wi-Fi password, the phone page's PIN). One card per kind is kept.
    /// </summary>
    static class QrCards
    {
        /// <summary>Per process: a file's name says nothing about its content.</summary>
        static readonly string Salt = Guid.NewGuid().ToString("N");

        /// <summary>Worker: the card of [text] at [px]² for [kind] (older cards of that kind go).</summary>
        public static string File(string kind, string text, int px)
        {
            var dir = Tizen.Applications.Application.Current.DirectoryInfo.Cache;
            var prefix = "qr_" + kind + "_";
            var f = Path.Combine(dir, prefix + Tls.Sha256Hex(Encoding.UTF8.GetBytes(Salt + "|" + px + "|" + text)).Substring(0, 16) + ".png");
            if (System.IO.File.Exists(f)) return f;
            var card = QrCode.Encode(text).Card(px);
            foreach (var old in Directory.GetFiles(dir, prefix + "*.png")) { try { System.IO.File.Delete(old); } catch { } }
            FileSync.WriteBytes(f, card);
            return f;
        }
    }
}
