// Portrait Switcher 1.0.1
// Switches NPC dialogue portraits between style folders with a hotkey. No game files are changed.
//
// Folders (inside the game folder):
//   BepInEx/PortraitSwitcher/Original/            - original portraits (created by the plugin)
//   BepInEx/PortraitSwitcher/Styles/<StyleName>/  - your styles
//       Jag_Portraits.png                         - a whole sprite sheet (same size and layout as the original)
//       Jag-D_0_Normal.png                        - or a single portrait (file name = sprite name from the log)
//   (files may also be placed in subfolders, e.g. Styles/Anime/Jag/Jag-D_0_Normal.png)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using SodaDen.Pacha.UI;
using UnityEngine;

namespace PortraitSwitcher
{
    [BepInPlugin("com.skyrithis.portraitswitcher", "Portrait Switcher", "1.0.1")]
    public class Plugin : BaseUnityPlugin
    {
        internal const string OriginalStyle = "Original";

        internal static ManualLogSource Log;
        internal static string OriginalDir;
        internal static string StylesDir;

        internal static ConfigEntry<bool> DumpPngs;
        internal static ConfigEntry<KeyboardShortcut> NextKey;
        internal static ConfigEntry<KeyboardShortcut> PrevKey;
        internal static ConfigEntry<string> ActiveStyle;

        internal static readonly HashSet<string> Seen = new HashSet<string>();
        internal static readonly List<string> StyleNames = new List<string>();
        internal static readonly Dictionary<string, Dictionary<string, string>> Files =
            new Dictionary<string, Dictionary<string, string>>();
        private static readonly Dictionary<string, Sprite> Cache = new Dictionary<string, Sprite>();

        private string toast = "";
        private float toastUntil;
        private GUIStyle toastStyle;

        private void Awake()
        {
            Log = Logger;

            NextKey = Config.Bind("Hotkeys", "NextStyle", new KeyboardShortcut(KeyCode.F7),
                "Switch to the next portrait style");
            PrevKey = Config.Bind("Hotkeys", "PreviousStyle", new KeyboardShortcut(KeyCode.F6),
                "Switch to the previous portrait style");
            ActiveStyle = Config.Bind("General", "ActiveStyle", OriginalStyle,
                "Active style (a folder name inside Styles, or Original)");
            DumpPngs = Config.Bind("General", "DumpOriginalPortraits", true,
                "Save the original portraits and sprite sheets as PNG into the Original folder (templates for making styles)");

            string root = Path.Combine(Paths.BepInExRootPath, "PortraitSwitcher");
            OriginalDir = Path.Combine(root, "Original");
            StylesDir = Path.Combine(root, "Styles");
            Directory.CreateDirectory(OriginalDir);
            Directory.CreateDirectory(StylesDir);

            Rescan();
            new Harmony("com.skyrithis.portraitswitcher").PatchAll();
            Log.LogInfo($"Portrait Switcher 1.0.1 loaded. Styles: {string.Join(", ", StyleNames.ToArray())}. Active: {ActiveStyle.Value}");
        }

        private void Update()
        {
            if (NextKey.Value.IsDown()) Switch(+1);
            else if (PrevKey.Value.IsDown()) Switch(-1);
        }

        private void Switch(int dir)
        {
            Rescan(); // picks up new folders without restarting the game
            int i = StyleNames.IndexOf(ActiveStyle.Value);
            if (i < 0) i = 0;
            i = (i + dir + StyleNames.Count) % StyleNames.Count;
            ActiveStyle.Value = StyleNames[i];
            toast = "Portraits: " + StyleNames[i];
            toastUntil = Time.unscaledTime + 2.5f;
            Log.LogInfo("Portrait style -> " + StyleNames[i]);
        }

        private void OnGUI()
        {
            if (Time.unscaledTime >= toastUntil) return;
            if (toastStyle == null)
            {
                toastStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            }
            Color old = GUI.color;
            GUI.color = Color.black;
            GUI.Label(new Rect(22, 22, 900, 40), toast, toastStyle);
            GUI.color = Color.white;
            GUI.Label(new Rect(20, 20, 900, 40), toast, toastStyle);
            GUI.color = old;
        }

        internal static void Rescan()
        {
            Files.Clear();
            StyleNames.Clear();
            StyleNames.Add(OriginalStyle);
            foreach (string dir in Directory.GetDirectories(StylesDir)
                         .OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string style = Path.GetFileName(dir);
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string f in Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories))
                {
                    map[Path.GetFileNameWithoutExtension(f)] = f;
                }
                Files[style] = map;
                StyleNames.Add(style);
            }
        }

        internal static readonly HashSet<string> SeenSheets = new HashSet<string>();
        private static readonly Dictionary<string, Texture2D> SheetCache = new Dictionary<string, Texture2D>();
        private static readonly HashSet<string> WarnedSheets = new HashSet<string>();
        private static readonly HashSet<string> EmptyRegions = new HashSet<string>();

        // A sprite sheet with the same size and layout as the original atlas:
        // we cut out the same area where the original portrait is located
        private static Sprite FromSheet(Sprite orig, string path)
        {
            long ticks = File.GetLastWriteTimeUtc(path).Ticks;
            string key = path + "|" + ticks + "|" + orig.name;
            if (Cache.TryGetValue(key, out Sprite cached) && cached != null) return cached;
            if (EmptyRegions.Contains(key)) return null;

            string sheetKey = path + "|" + ticks;
            if (!SheetCache.TryGetValue(sheetKey, out Texture2D sheet) || sheet == null)
            {
                sheet = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(sheet, File.ReadAllBytes(path)))
                {
                    Log.LogError("Can't load sheet: " + path);
                    return null;
                }
                sheet.name = Path.GetFileNameWithoutExtension(path);
                sheet.wrapMode = TextureWrapMode.Clamp;
                sheet.filterMode = orig.texture.filterMode;
                SheetCache[sheetKey] = sheet;
            }

            if (sheet.width != orig.texture.width || sheet.height != orig.texture.height)
            {
                if (WarnedSheets.Add(sheetKey))
                    Log.LogWarning($"Sheet {sheet.name}: size {sheet.width}x{sheet.height} differs from the original {orig.texture.width}x{orig.texture.height}. The sheet is ignored; keep the original size and layout.");
                return null;
            }

            Rect rect = orig.textureRect;

            // This area of the sheet is fully transparent (the style has no such portrait):
            // show the original portrait instead of an invisible one
            if (IsRegionEmpty(sheet, rect))
            {
                EmptyRegions.Add(key);
                Log.LogInfo($"Sheet {sheet.name}: no portrait at the place of {orig.name}, showing the original.");
                return null;
            }

            var pivot = new Vector2(orig.pivot.x / rect.width, orig.pivot.y / rect.height);
            Sprite sp = Sprite.Create(sheet, rect, pivot, orig.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sp.name = orig.name;
            Cache[key] = sp;
            return sp;
        }

        private static bool IsRegionEmpty(Texture2D tex, Rect r)
        {
            int x = Mathf.Clamp(Mathf.RoundToInt(r.x), 0, tex.width - 1);
            int y = Mathf.Clamp(Mathf.RoundToInt(r.y), 0, tex.height - 1);
            int w = Mathf.Min(Mathf.RoundToInt(r.width), tex.width - x);
            int h = Mathf.Min(Mathf.RoundToInt(r.height), tex.height - y);
            if (w <= 0 || h <= 0) return true;

            Color[] pixels = tex.GetPixels(x, y, w, h);
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i].a > 0.01f) return false;
            }
            return true;
        }

        // Returns the replacement sprite, or null (then the game shows the original)
        internal static Sprite GetReplacement(Sprite orig)
        {
            string style = ActiveStyle.Value;
            if (style == OriginalStyle) return null;
            if (!Files.TryGetValue(style, out var map)) return null;
            if (!map.TryGetValue(orig.name, out string path))
            {
                // no single PNG: try a sprite sheet named after the original atlas
                if (orig.texture != null && map.TryGetValue(orig.texture.name, out string sheetPath))
                    return FromSheet(orig, sheetPath);
                return null;
            }

            string key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;
            if (Cache.TryGetValue(key, out Sprite cached) && cached != null) return cached;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(tex, File.ReadAllBytes(path)))
            {
                Log.LogError("Can't load PNG: " + path);
                return null;
            }
            tex.name = Path.GetFileNameWithoutExtension(path);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = orig.texture != null ? orig.texture.filterMode : FilterMode.Bilinear;

            if (tex.width != Mathf.RoundToInt(orig.rect.width) || tex.height != Mathf.RoundToInt(orig.rect.height))
            {
                Log.LogWarning($"Size differs for {orig.name}: original {orig.rect.width}x{orig.rect.height}, yours {tex.width}x{tex.height}. Pivot offset in pixels is kept; check the position in game.");
            }

            // the original pivot is given in pixels relative to the sprite's rectangle
            Vector2 pivotPx = orig.pivot;
            var pivot = new Vector2(pivotPx.x / tex.width, pivotPx.y / tex.height);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), pivot,
                orig.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            sp.name = orig.name;
            Cache[key] = sp;
            return sp;
        }
    }

    [HarmonyPatch]
    internal static class PortraitPatch
    {
        // The UpdateForData(Sprite, IEnumerable<ColorSwap>, bool) overload
        private static MethodBase TargetMethod()
        {
            return AccessTools.GetDeclaredMethods(typeof(PortraitElement)).First(m =>
                m.Name == "UpdateForData"
                && m.GetParameters().Length == 3
                && m.GetParameters()[0].ParameterType == typeof(Sprite));
        }

        // The parameter name must match the original: resolvedPortrait
        private static void Prefix(ref Sprite resolvedPortrait)
        {
            try
            {
                if (resolvedPortrait == null) return;
                Sprite orig = resolvedPortrait;
                string name = orig.name;

                if (Plugin.Seen.Add(name))
                {
                    Rect r = orig.rect;
                    Plugin.Log.LogInfo($"[Portrait] name='{name}' size={r.width}x{r.height} pivot={orig.pivot} ppu={orig.pixelsPerUnit}");
                    if (Plugin.DumpPngs.Value)
                    {
                        Dump(orig, name);
                        if (orig.texture != null && Plugin.SeenSheets.Add(orig.texture.name)) DumpSheet(orig.texture);
                    }
                }

                Sprite replacement = Plugin.GetReplacement(orig);
                if (replacement != null) resolvedPortrait = replacement;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Portrait prefix error: " + e);
            }
        }

        private static void DumpSheet(Texture2D tex)
        {
            string dir = Path.Combine(Plugin.OriginalDir, "Sheets");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, tex.name + ".png");
            if (File.Exists(path)) return;

            RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                Texture2D copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                copy.Apply();
                File.WriteAllBytes(path, copy.EncodeToPNG());
                UnityEngine.Object.Destroy(copy);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        private static void Dump(Sprite sprite, string name)
        {
            string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            string path = Path.Combine(Plugin.OriginalDir, safe + ".png");
            if (File.Exists(path)) return;

            Rect rect = sprite.textureRect;
            int w = Mathf.RoundToInt(rect.width);
            int h = Mathf.RoundToInt(rect.height);

            RenderTexture rt = RenderTexture.GetTemporary(sprite.texture.width, sprite.texture.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prev = RenderTexture.active;
            try
            {
                Graphics.Blit(sprite.texture, rt);
                RenderTexture.active = rt;
                Texture2D copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(rect.x, rect.y, w, h), 0, 0);
                copy.Apply();
                File.WriteAllBytes(path, copy.EncodeToPNG());
                UnityEngine.Object.Destroy(copy);
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
            }
        }
    }
}
