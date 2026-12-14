// AccentColorizerFix - replacement for krlvm's AccentColorizer-E11.
//
// Why it exists: E11 recolors File Explorer's glyph SVGs by find/replace of the
// *last* accent it remembers. If any file is locked (Windows keeps many open),
// E11 throws an IOException and dies mid-run. Then half the icons keep the old
// color, its saved "last accent" no longer matches, and every later run
// misses those icons forever.
//
// How this one avoids that:
//  1. It keeps a pristine template copy of every icon (original Windows blue)
//     and always renders  template -> current accent. Old colors are never searched
//     for, so no previous accent can survive.
//  2. Locked files are replaced by moving them aside (rename works even while
//     Windows has them open) instead of crashing.
//  3. Every exception is caught and logged; the process never dies on a bad file.
//  4. It re-checks every icon every 30 s and after every accent change, and repairs
//     any that do not match (including ones a Windows update reset).
//
// Usage:  AccentColorizerFix.exe             run in background (single instance)
//         AccentColorizerFix.exe -once       apply once and exit
//         AccentColorizerFix.exe -snapshot   (re)build templates from current icons
//                                            (only valid while icons are original blue)
//         AccentColorizerFix.exe -takeownership   (elevated) grant write access to the icons

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

static class AccentColorizerFix
{
    // Colors the shipped Windows glyphs use for the accent parts.
    const string BaseLight = "#0078D4"; // theme-light  -> ImmersiveSystemAccent
    const string BaseDark  = "#4CC2FF"; // theme-dark   -> ImmersiveSystemAccentLight2

    const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    const string SubPath   = @"FileExplorerExtensions\Assets\images\contrast-standard";
    const string TrashDir  = "_acfix_trash";

    static string Home;          // folder next to the exe: templates, log
    static string TemplateRoot;
    static string LogPath;
    static readonly object Gate = new object();
    static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
    static DateTime lastElevationAttempt = DateTime.MinValue;

    [STAThread]
    static int Main(string[] args)
    {
        Home = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
        TemplateRoot = Path.Combine(Home, "templates");
        LogPath = Path.Combine(Home, "log.txt");

        string mode = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        try
        {
            if (mode == "-takeownership") return TakeOwnership();
            if (mode == "-snapshot") return Snapshot();
            if (mode == "-once") { ApplyAll("manual"); return 0; }
        }
        catch (Exception ex) { Log("FATAL " + ex); return 1; }

        bool created;
        using (var mutex = new Mutex(true, @"Local\AccentColorizerFix", out created))
        {
            if (!created) return 0; // already running
            Log("started");
            RunForever();
        }
        return 0;
    }

    // ---------------------------------------------------------------- daemon

    static void RunForever()
    {
        // Read the signature before applying, so a change that lands during the
        // startup pass is still seen as a change on the next loop.
        string lastSig = AccentSignature();
        SafeApply("startup");

        while (true)
        {
            bool changed = WaitForAccentChange(30000);
            try
            {
                if (changed) Thread.Sleep(1500); // let Windows finish writing the palette
                string sig = AccentSignature();
                if (sig != lastSig)
                {
                    Log("accent changed: " + sig);
                    lastSig = sig;
                    SafeApply("accent change");
                }
                else
                {
                    SafeApply(null); // periodic self-heal; logs only if it had to fix something
                }
            }
            catch (Exception ex) { Log("loop error " + ex.Message); Thread.Sleep(5000); }
        }
    }

    [DllImport("advapi32.dll")]
    static extern int RegNotifyChangeKeyValue(IntPtr hKey, bool watchSubtree, int filter, IntPtr hEvent, bool async);

    static bool WaitForAccentChange(int timeoutMs)
    {
        try
        {
            using (var key = Registry.CurrentUser.OpenSubKey(AccentKey))
            using (var ev = new AutoResetEvent(false))
            {
                if (key == null) { Thread.Sleep(timeoutMs); return false; }
                // REG_NOTIFY_CHANGE_LAST_SET = 4
                int rc = RegNotifyChangeKeyValue(key.Handle.DangerousGetHandle(), true, 4,
                                                 ev.SafeWaitHandle.DangerousGetHandle(), true);
                if (rc != 0) { Thread.Sleep(timeoutMs); return false; }
                return ev.WaitOne(timeoutMs);
            }
        }
        catch { Thread.Sleep(timeoutMs); return false; }
    }

    static void SafeApply(string reason)
    {
        try { ApplyAll(reason); }
        catch (Exception ex) { Log("apply error " + ex); }
    }

    // ---------------------------------------------------------------- colors

    static string AccentSignature()
    {
        string light, dark;
        GetTargets(out light, out dark);
        return light + "/" + dark;
    }

    // AccentPalette = 8 RGBA entries: Light3, Light2, Light1, Accent, Dark1, Dark2, Dark3, (unused)
    static void GetTargets(out string light, out string dark)
    {
        light = BaseLight; dark = BaseDark;
        using (var key = Registry.CurrentUser.OpenSubKey(AccentKey))
        {
            var pal = key == null ? null : key.GetValue("AccentPalette") as byte[];
            if (pal != null && pal.Length >= 16)
            {
                dark  = Hex(pal, 1 * 4);
                light = Hex(pal, 3 * 4);
            }
        }
    }

    static string Hex(byte[] b, int i)
    {
        return string.Format("#{0:X2}{1:X2}{2:X2}", b[i], b[i + 1], b[i + 2]);
    }

    // ---------------------------------------------------------------- folders

    static List<string> GlyphRoots()
    {
        var list = new List<string>();
        string sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps");
        foreach (var baseDir in new[] { sys, Path.Combine(sys, "SxS") })
        {
            if (!Directory.Exists(baseDir)) continue;
            string[] pkgs;
            try { pkgs = Directory.GetDirectories(baseDir); } catch { continue; }
            foreach (var pkg in pkgs)
            {
                string p = Path.Combine(pkg, SubPath);
                if (Directory.Exists(p)) list.Add(p);
            }
        }
        return list;
    }

    static string TemplateDirFor(string root, string theme)
    {
        // templates\<package folder name>\<theme>
        string pkg = new DirectoryInfo(root).Parent.Parent.Parent.Parent.Name;
        return Path.Combine(TemplateRoot, pkg, theme);
    }

    // ---------------------------------------------------------------- snapshot

    static int Snapshot()
    {
        int n = 0;
        foreach (var root in GlyphRoots())
        {
            foreach (var theme in new[] { "theme-light", "theme-dark" })
            {
                string src = Path.Combine(root, theme);
                if (!Directory.Exists(src)) continue;
                string dst = TemplateDirFor(root, theme);
                Directory.CreateDirectory(dst);
                foreach (var f in Directory.GetFiles(src, "*.svg"))
                {
                    File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                    n++;
                }
            }
        }
        Log("snapshot: " + n + " templates saved");
        Console.WriteLine("snapshot: " + n + " templates saved to " + TemplateRoot);
        return n > 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- apply

    static void ApplyAll(string reason)
    {
        lock (Gate)
        {
            string light, dark;
            GetTargets(out light, out dark);

            int fixedCount = 0, failed = 0, denied = 0, total = 0;
            foreach (var root in GlyphRoots())
            {
                CleanTrash(root);
                foreach (var theme in new[] { "theme-light", "theme-dark" })
                {
                    string dir = Path.Combine(root, theme);
                    if (!Directory.Exists(dir)) continue;
                    string tdir = TemplateDirFor(root, theme);
                    Directory.CreateDirectory(tdir);
                    string baseColor = theme == "theme-light" ? BaseLight : BaseDark;
                    string target = theme == "theme-light" ? light : dark;

                    string[] files;
                    try { files = Directory.GetFiles(dir, "*.svg"); } catch (Exception ex) { Log("list " + dir + ": " + ex.Message); continue; }

                    foreach (var file in files)
                    {
                        total++;
                        try
                        {
                            string tfile = Path.Combine(tdir, Path.GetFileName(file));
                            string current = File.ReadAllText(file);

                            // Template rules:
                            //  - no template yet (new icon from a Windows update)  -> adopt the file as is
                            //  - file still has the stock base color but differs from what we would
                            //    produce -> Windows shipped a new version; adopt it.
                            // Files we wrote contain the target color, not the base color, so they
                            // are never adopted (when target == base, output == template anyway).
                            string template = File.Exists(tfile) ? File.ReadAllText(tfile) : null;
                            if (template == null ||
                                (current != template && LooksStock(current, baseColor)
                                 && current != Recolor(template, baseColor, target)))
                            {
                                File.WriteAllText(tfile, current, Utf8NoBom);
                                template = current;
                                Log("template adopted: " + tfile);
                            }

                            string expected = Recolor(template, baseColor, target);

                            if (current == expected) continue;
                            WriteRobust(root, file, expected);
                            fixedCount++;
                        }
                        catch (UnauthorizedAccessException ex) { denied++; failed++; Log("denied " + file + ": " + ex.Message); }
                        catch (Exception ex) { failed++; Log("failed " + file + ": " + ex.Message); }
                    }
                }
            }

            if (reason != null || fixedCount > 0 || failed > 0)
                Log(string.Format("{0}: light={1} dark={2} icons={3} recolored={4} failed={5}",
                                  reason ?? "self-heal", light, dark, total, fixedCount, failed));

            if (denied > 0) RequestElevation();
        }
    }

    static string Recolor(string svg, string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase)) return svg;
        return Regex.Replace(svg, Regex.Escape(from), to, RegexOptions.IgnoreCase);
    }

    static bool LooksStock(string svg, string baseColor)
    {
        return svg.IndexOf(baseColor, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    // Write even if Windows holds the file open: move the locked file aside, then put the new one in place.
    static void WriteRobust(string root, string file, string content)
    {
        try
        {
            File.WriteAllText(file, content, Utf8NoBom);
        }
        catch (IOException)
        {
            string trash = Path.Combine(root, TrashDir);
            Directory.CreateDirectory(trash);
            string stamp = DateTime.Now.Ticks.ToString();
            string tmp = Path.Combine(trash, Path.GetFileName(file) + "." + stamp + ".new");
            string old = Path.Combine(trash, Path.GetFileName(file) + "." + stamp + ".old");
            File.WriteAllText(tmp, content, Utf8NoBom);
            File.Move(file, old);
            try { File.Move(tmp, file); }
            catch { File.Move(old, file); throw; } // put the original back rather than leave a hole
        }

        if (File.ReadAllText(file) != content)
            throw new IOException("verify failed after write");
    }

    static void CleanTrash(string root)
    {
        string trash = Path.Combine(root, TrashDir);
        if (!Directory.Exists(trash)) return;
        foreach (var f in Directory.GetFiles(trash))
        {
            try { File.Delete(f); } catch { } // still locked; next pass
        }
    }

    // ---------------------------------------------------------------- permissions

    static void RequestElevation()
    {
        if ((DateTime.Now - lastElevationAttempt).TotalHours < 6) return;
        lastElevationAttempt = DateTime.Now;
        try
        {
            var psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "-takeownership");
            psi.Verb = "runas";
            psi.UseShellExecute = true;
            var p = Process.Start(psi);
            if (p != null) p.WaitForExit(120000);
            Log("elevation for write access requested");
        }
        catch (Exception ex) { Log("elevation declined: " + ex.Message); }
    }

    static int TakeOwnership()
    {
        foreach (var root in GlyphRoots())
        {
            Run("takeown.exe", "/R /D Y /F \"" + root + "\"");
            Run("icacls.exe", "\"" + root + "\" /grant *S-1-5-11:F /T /C");
        }
        Log("takeownership done");
        return 0;
    }

    static void Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(exe, args);
        psi.UseShellExecute = false; psi.CreateNoWindow = true;
        using (var p = Process.Start(psi)) p.WaitForExit();
    }

    // ---------------------------------------------------------------- log

    static void Log(string msg)
    {
        try
        {
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 512 * 1024)
                File.Delete(LogPath);
            File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine);
        }
        catch { }
    }
}
