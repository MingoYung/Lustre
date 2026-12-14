using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// These stand-ins are compiled only by tests/Run.ps1. The test process has no
// desktop wallpaper API, host control or access to the production preferences.
internal static class Options {
    internal static readonly string Base = AppDomain.CurrentDomain.BaseDirectory;
    internal static readonly string Walls = Path.Combine(Base, "wallpapers");
    internal static int Refreshes;
    internal static void RefreshHost() { Refreshes++; }
}

internal static class Desktop {
    internal static string CurrentPath = Path.Combine(Options.Walls, "start.png");
    internal static bool IgnoreNext;
    internal static string[] Monitors() { return new[] { "offline", "primary" }; }
    internal static bool Connected(string id) { return id == "primary"; }
    internal static bool Primary(string id) { return id == "primary"; }
    internal static string Current(string id) { return Connected(id) ? CurrentPath : ""; }
    internal static void Apply(string path, string id) {
        if (!Connected(id) || !File.Exists(path)) throw new InvalidOperationException();
        if (!IgnoreNext) CurrentPath = path;
        IgnoreNext = false;
    }
}

internal static class Offline {
    static int passed;
    static void Check(bool ok, string name) {
        if (!ok) throw new Exception("FAIL " + name);
        Console.WriteLine("PASS " + name);
        passed++;
    }

    static bool Throws<T>(Action operation) where T : Exception {
        try { operation(); }
        catch (T) { return true; }
        return false;
    }

    // A black/white step makes the transition through the blur measurable.
    static void WriteImage(string path, bool split) {
        const int w = 96, h = 48;
        var pixels = new int[w*h];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = split && i % w < w/2 ? unchecked((int)0xff000000) : -1;
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, 4*w);
        File.WriteAllBytes(path, Pictures.Png(bmp));
    }

    static void LibraryChecks(string steam) {
        string source = Path.Combine(Options.Base, "山谷 · 晨光.png");
        WriteImage(source, true);
        string project = Path.Combine(steam, "workshop", "content", "431960", "42");
        Directory.CreateDirectory(project);
        File.Copy(source, Path.Combine(project, "image.png"));
        File.WriteAllText(Path.Combine(project, "project.json"),
            "{\"type\":\"image\",\"file\":\"image.png\",\"title\":\"Fixture\"}");

        var catalog = new Catalog();
        catalog.Scan();
        string startPath = catalog.Items.Single(p => p.Active).Local;
        var sample = catalog.Items.Single(p => p.Workshop);
        Check(startPath == Desktop.CurrentPath && sample.Key == "we-42" &&
              Pictures.Load(sample, 1, 0).W == 96, "discover overridden Steam library and primary display");

        string key = catalog.Import(source);
        Check(catalog.Import(source) == key, "deduplicate imported image by content");
        catalog.Scan();
        var saved = catalog.Items.Single(p => p.Key == key);
        catalog.Favorite(saved);
        catalog = new Catalog();
        catalog.Scan();
        saved = catalog.Items.Single(p => p.Key == key);
        Check(saved.Star && saved.Saved && saved.Title == Path.GetFileNameWithoutExtension(source),
              "retain favorite and Unicode title after reloading the index");

        catalog.Apply(saved, Pictures.Load(saved, 0, 0), 0);
        Check(saved.Active && Desktop.CurrentPath == saved.Local && Options.Refreshes == 1,
              "notify host after a confirmed wallpaper switch");
        Check(Throws<InvalidOperationException>(() => catalog.Remove(saved)) && File.Exists(saved.Local),
              "protect the active image");
        var start = catalog.Items.Single(p => p.Local == startPath);
        Desktop.IgnoreNext = true;
        Check(Throws<IOException>(() => catalog.Apply(start, Pictures.Load(start, 0, 0), 0)) &&
              Desktop.CurrentPath == saved.Local && saved.Active && Options.Refreshes == 1,
              "roll back when Windows ignores a wallpaper change");
        catalog.Apply(start, Pictures.Load(start, 0, 0), 0);
        catalog.Remove(saved);
        Check(File.Exists(source) && !catalog.Items.Any(p => p.Key == key) &&
              start.Local == Desktop.CurrentPath, "removing a copy preserves the original and active wallpaper");

        var index = Path.Combine(Options.Walls, "library.json");
        File.WriteAllText(index, "{invalid");
        var damaged = new Catalog();
        Check(damaged.Error.Length > 0 && Throws<IOException>(damaged.Persist) &&
              File.ReadAllText(index) == "{invalid", "preserve a damaged index for recovery");
    }

    static int[] Intensities(WallpaperGlass glass) {
        // Read the CPU buffer before composition, without creating an Explorer window.
        var field = typeof(WallpaperGlass).GetField("pixels", BindingFlags.Instance | BindingFlags.NonPublic);
        var pixels = (int[])field.GetValue(glass);
        return pixels.Select(p => p & 255).ToArray();
    }

    static void GlassChecks() {
        var bounds = new Rectangle(0, 0, 96, 48);
        var solid = new WallpaperGlass(Desktop.CurrentPath, bounds, 64, 20);
        Check(solid.Opacity == 51 && Intensities(solid).All(y => y == 255),
              "maximum blur preserves a flat field through the screen edges");
        var edge = Path.Combine(Options.Base, "edge.png");
        WriteImage(edge, true);
        var ramp = Intensities(new WallpaperGlass(edge, bounds, 8, 20));
        // The source has a 2:1 aspect ratio and both axes are scaled equally.
        var row = ramp.Take((int)Math.Sqrt(2 * ramp.Length)).ToArray();
        Check(row.First() == 0 && row.Last() == 255 && row.Distinct().Count() > 6 &&
              row.SequenceEqual(row.OrderBy(y => y)), "blur produces a smooth monotone transition");
        File.Delete(edge);
        Check(!File.Exists(edge), "release the source file after filtering");
    }

    [STAThread]
    static int Main() {
        try {
            var dir = new DirectoryInfo(Options.Base);
            Guid id;
            if (dir.Parent == null || dir.Parent.Name != "work" || !dir.Name.StartsWith("checks-") ||
                !Guid.TryParseExact(dir.Name.Substring(7), "N", out id) || Directory.Exists(Options.Walls))
                throw new InvalidOperationException("Run in a fresh directory with tests/Run.ps1");
            string steam = Path.Combine(Options.Base, "steamapps");
            Environment.SetEnvironmentVariable("LUSTRE_STEAMAPPS", steam);
            Environment.SetEnvironmentVariable("LUSTRE_FFMPEG", "relative.exe");
            Check(LocalTools.FFmpeg() == null, "ignore relative tool paths");
            Directory.CreateDirectory(Options.Walls);
            WriteImage(Desktop.CurrentPath, false);
            LibraryChecks(steam);
            GlassChecks();
            Console.WriteLine("{0} checks passed.", passed);
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
