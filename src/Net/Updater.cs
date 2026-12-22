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
    /// Self-update from the GitHub releases: download the newest installer, run it silently over this
    /// game folder, and quit so it can replace the plugin. The installer starts the game again when done.
    /// </summary>
    internal static class Updater
    {
        private const string LatestRelease = "https://api.github.com/repos/DillanMcDonald/dressmaker-multiplayer/releases/latest";
        private const string Agent = "DressmakerMultiplayer-Updater";

        public static bool Busy { get; private set; }
        /// <summary>Progress or error for the menu to show; empty when idle.</summary>
        public static string Status { get; private set; } = "";

        /// <summary>True if <paramref name="theirs"/> is a newer version than ours.</summary>
        public static bool IsNewer(string theirs) =>
            Version.TryParse(theirs?.TrimStart('v'), out var t) && Version.TryParse(Plugin.Version, out var mine) && t > mine;

        public static void Start()
        {
            if (Busy) return;
            Plugin.Instance.StartCoroutine(Run());
        }

        private static IEnumerator Run()
        {
            Busy = true;
            Status = "Looking for the newest version...";
            string tag = null, url = null, file = null;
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
                    var asset = release["assets"]?.FirstOrDefault(a => ((string)a["name"])?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true);
                    url = (string)asset?["browser_download_url"];
                    file = (string)asset?["name"];
                }
                catch (Exception e) { Plugin.Log.LogWarning("Release info unreadable: " + e.Message); }
            }
            if (url == null) { Fail("Couldn't find an installer in the newest release."); yield break; }
            if (!IsNewer(tag)) { Fail($"You already have the newest version (v{Plugin.Version})."); yield break; }

            string path = Path.Combine(Path.GetTempPath(), Path.GetFileName(file));
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, new DownloadHandlerFile(path) { removeFileOnAbort = true }, null))
            {
                req.SetRequestHeader("User-Agent", Agent);
                var op = req.SendWebRequest();
                while (!op.isDone)
                {
                    Status = $"Downloading {tag}... {Mathf.RoundToInt(req.downloadProgress * 100)}%";
                    yield return null;
                }
                if (req.result != UnityWebRequest.Result.Success) { Fail("The download failed (" + req.error + ")."); yield break; }
            }

            Status = $"Installing {tag}. The game will close and open again by itself.";
            Plugin.Log.LogInfo($"Running updater {path}");
            yield return new WaitForSecondsRealtime(2f);
            try
            {
                // /RELAUNCH: our installer's own switch to start the game through Steam when it finishes.
                Process.Start(new ProcessStartInfo(path, $"/SILENT /SUPPRESSMSGBOXES /NORESTART /RELAUNCH \"/DIR={Paths.GameRootPath}\"") { UseShellExecute = true });
            }
            catch (Exception e) { Fail("Couldn't start the installer: " + e.Message); yield break; }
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
