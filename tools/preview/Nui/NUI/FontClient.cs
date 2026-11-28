using System.Collections.Generic;
using System.IO;
using Navi.Preview;

namespace Tizen.NUI
{
    /// <summary>
    /// DALi's font client: AddCustomFontDirectory makes the fonts of a folder known by family name (fontconfig's app
    /// fonts). The preview measures every label with Roboto (.tools/Roboto.ttf) whatever the family, so it only notes
    /// the folder and answers whether it exists.
    /// </summary>
    public class FontClient : BaseHandle
    {
        static FontClient instance;
        readonly List<string> folders = new List<string>();

        FontClient() { }

        public static FontClient Instance => instance ?? (instance = new FontClient());

        public bool AddCustomFontDirectory(string path)
        {
            bool ok = Directory.Exists(path);
            if (ok && !folders.Contains(path)) folders.Add(path);
            Host.Note("fonts: " + path + (ok ? " added (the preview measures with Roboto anyway)" : " missing"));
            return ok;
        }
    }
}
