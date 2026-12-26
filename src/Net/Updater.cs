using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BepInEx;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace DressmakerVersus.Net
{
    /// <summary>
    /// Self-update from the GitHub releases. Normally swaps in the release's plugin DLL (a loaded DLL can't be
    /// overwritten but can be renamed), then quits and has the game started again through Steam once it has closed.
    /// If the DLL can't be swapped (no asset, no write access), falls back to the release's installer: run silently
    /// on Windows; on a Mac the installer package opens for the player to click through.
    /// </summary>
    internal static class Updater
    {
        private const string LatestRelease = "https://api.github.com/repos/DillanMcDonald/dressmaker-multiplayer/releases/latest";
        private const string Agent = "DressmakerMultiplayer-Updater";
        private const string PluginAsset = "DressmakerMultiplayer.dll";
        private const string OldSuffix = ".old", NewSuffix = ".new";

        public static bool Busy { get; private set; }
        /// <summary>Progress or error for the menu to show; empty when idle.</summary>
        public static string Status { get; private set; } = "";

        private static string PluginPath => typeof(Updater).Assembly.Location;

        private static bool Mac => Application.platform == RuntimePlatform.OSXPlayer;

        /// <summary>This platform's installer among a release's assets: the Windows setup, or the Mac package (not its uninstaller).</summary>
        private static bool IsInstaller(string name) =>
            name != null && (Mac
                ? name.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase) && name.IndexOf("Uninstall", StringComparison.OrdinalIgnoreCase) < 0
                : name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

        /// <summary>True if <paramref name="theirs"/> is a newer version than ours.</summary>
        public static bool IsNewer(string theirs) =>
            Version.TryParse(theirs?.TrimStart('v'), out var t) && Version.TryParse(Plugin.Version, out var mine) && t > mine;

        /// <summary>On startup: remove what the last update left next to the plugin (nothing has them open now).</summary>
        public static void CleanUp()
        {
            foreach (var suffix in new[] { OldSuffix, NewSuffix })
            {
                try { if (File.Exists(PluginPath + suffix)) File.Delete(PluginPath + suffix); }
                catch (Exception e) { Plugin.Log.LogWarning($"Couldn't remove {PluginPath + suffix}: {e.Message}"); }
            }
        }

        public static void Start()
        {
            if (Busy) return;
            Plugin.Instance.StartCoroutine(Run());
        }

        private static IEnumerator Run()
        {
            Busy = true;
            Status = "Looking for the newest version...";
            string tag = null, dllUrl = null, exeUrl = null, exeName = null;
            using (var req = UnityWebRequest.Get(LatestRelease))
            {
                req.SetRequestHeader("User-Agent", Agent);
                req.SetRequestHeader("Accept", "application/vnd.github+json");
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { Fail("Couldn't reach GitHub (" + req.error + ")."); yield break; }
                try
                {
                    var release = JObject.Parse(req.downloadHandler.text);
                    tag = (string)release["tag_name"];
                    var assets = release["assets"]?.ToList() ?? new System.Collections.Generic.List<JToken>();
                    dllUrl = (string)assets.FirstOrDefault(a => (string)a["name"] == PluginAsset)?["browser_download_url"];
                    var exe = assets.FirstOrDefault(a => IsInstaller((string)a["name"]));
                    exeUrl = (string)exe?["browser_download_url"];
                    exeName = (string)exe?["name"];
                }
                catch (Exception e) { Plugin.Log.LogWarning("Release info unreadable: " + e.Message); }
            }
            if (tag == null || (dllUrl == null && exeUrl == null)) { Fail("Couldn't find the newest release."); yield break; }
            if (!IsNewer(tag)) { Fail($"You already have the newest version (v{Plugin.Version})."); yield break; }

            // 1) Swap the plugin DLL in place.
            if (dllUrl != null)
            {
                string fresh = PluginPath + NewSuffix;
                bool ok = false;
                yield return Download(dllUrl, fresh, tag, r => ok = r);
                if (!ok) yield break;
                if (TrySwap(fresh))
                {
                    Status = $"Updated to {tag}. The game will close and open again by itself.";
                    Plugin.Log.LogInfo($"Plugin swapped for {tag}; restarting");
                    yield return new WaitForSecondsRealtime(2f);
                    RestartThroughSteam();
                    yield break;
                }
                if (exeUrl == null) { Fail("The update couldn't be put in place."); yield break; }
            }

            // 2) Fall back to the installer.
            string setup = Path.Combine(Path.GetTempPath(), Path.GetFileName(exeName));
            bool got = false;
            yield return Download(exeUrl, setup, tag, r => got = r);
            if (!got) yield break;
            if (Mac)
            {
                // A Mac package can't run silently without an admin password; open it for the player instead.
                Status = $"Opening the {tag} installer. The game will close; start it again once the installer's done.";
                Plugin.Log.LogInfo($"Opening installer {setup}");
                yield return new WaitForSecondsRealtime(2f);
                try { Process.Start(new ProcessStartInfo("/usr/bin/open", $"\"{setup}\"") { UseShellExecute = false }); }
                catch (Exception e) { Fail("Couldn't open the installer: " + e.Message); yield break; }
                Application.Quit();
                yield break;
            }
            Status = $"Installing {tag}. The game will close and open again by itself.";
            Plugin.Log.LogInfo($"Running installer {setup}");
            yield return new WaitForSecondsRealtime(2f);
            try
            {
                // /RELAUNCH: our installer's own switch to start the game through Steam when it finishes.
                Process.Start(new ProcessStartInfo(setup, $"/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH \"/DIR={Paths.GameRootPath}\"") { UseShellExecute = true });
            }
            catch (Exception e) { Fail("Couldn't start the installer: " + e.Message); yield break; }
            Application.Quit();
        }

        private static IEnumerator Download(string url, string path, string tag, Action<bool> done)
        {
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, new DownloadHandlerFile(path) { removeFileOnAbort = true }, null))
            {
                req.SetRequestHeader("User-Agent", Agent);
                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    Status = $"Downloading {tag}... {Mathf.RoundToInt(req.downloadProgress * 100)}%";
                    yield return null;
                }
                bool ok = req.result == UnityWebRequest.Result.Success;
                if (!ok) Fail("The download failed (" + req.error + ").");
                done(ok);
            }
        }

        /// <summary>Rename the running plugin aside and move the new one into its place; puts the old one back on failure.</summary>
        private static bool TrySwap(string fresh)
        {
            string target = PluginPath, old = target + OldSuffix;
            try
            {
                if (File.Exists(old)) File.Delete(old);
                File.Move(target, old);
                try { File.Move(fresh, target); }
                catch { File.Move(old, target); throw; }
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Couldn't swap the plugin DLL, falling back to the installer: " + e.Message);
                try { File.Delete(fresh); } catch { }
                return false;
            }
        }

        /// <summary>Quit, and start the game again through Steam once this process has exited.</summary>
        private static void RestartThroughSteam()
        {
            int pid = Process.GetCurrentProcess().Id;
            try
            {
                if (Mac)
                    Process.Start(new ProcessStartInfo("/bin/sh",
                        $"-c \"while kill -0 {pid} 2>/dev/null; do sleep 0.5; done; sleep 2; /usr/bin/open steam://rungameid/4019220\"")
                    { UseShellExecute = false, CreateNoWindow = true });
                else
                    Process.Start(new ProcessStartInfo("powershell.exe",
                        $"-NoProfile -WindowStyle Hidden -Command \"Wait-Process -Id {pid} -ErrorAction SilentlyContinue; Start-Sleep 2; Start-Process 'steam://rungameid/4019220'\"")
                    { UseShellExecute = false, CreateNoWindow = true });
            }
            catch (Exception e) { Plugin.Log.LogWarning("Couldn't schedule the restart; start the game again yourself. " + e.Message); }
            Application.Quit();
        }

        private static void Fail(string message)
        {
            Plugin.Log.LogWarning("Update: " + message);
            Status = message;
            Busy = false;
        }
    }
}
