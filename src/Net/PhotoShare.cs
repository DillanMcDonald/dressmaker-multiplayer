using System;
using System.Runtime.InteropServices;
using Steamworks;
using UnityEngine;

namespace DressmakerVersus.Net
{
    /// <summary>
    /// Sends each finished dress's photo to the other players, peer to peer over Steam
    /// (lobby chat caps messages at 4 KB; a photo is tens of KB). Message: round index (4 bytes), whose dress it is
    /// (8 bytes; the host forwards photos to a player who rejoins), then the JPEG.
    /// </summary>
    internal static class PhotoShare
    {
        private const int Channel = 7;
        private const int Width = 960, Height = 540, Quality = 80;
        private static readonly IntPtr[] Inbox = new IntPtr[16];
        private const int Header = 12;
        private static Callback<SteamNetworkingMessagesSessionRequest_t> _sessionRequest;

        public static bool Hooked => _sessionRequest != null;

        /// <summary>(whose dress, round, JPEG bytes) for each photo that arrives.</summary>
        public static event Action<CSteamID, int, byte[]> Received;

        public static void EnsureHooked()
        {
            if (_sessionRequest != null || !SteamLobby.Ready) return;
            // Only accept photos from people at our table.
            _sessionRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(r =>
            {
                var who = r.m_identityRemote;
                if (SteamLobby.Find(who.GetSteamID()) != null) SteamNetworkingMessages.AcceptSessionWithUser(ref who);
            });
            SteamNetworkingUtils.InitRelayNetworkAccess();
        }

        public static void SendToOthers(int round, byte[] jpeg)
        {
            foreach (var m in SteamLobby.Members)
                if (m.id != SteamLobby.Me) SendTo(m.id, round, SteamLobby.Me, jpeg);
        }

        /// <summary>One photo to one player: our own, or (for a player who rejoined) someone else's we already have.</summary>
        public static void SendTo(CSteamID to, int round, CSteamID owner, byte[] jpeg)
        {
            var data = new byte[Header + jpeg.Length];
            BitConverter.GetBytes(round).CopyTo(data, 0);
            BitConverter.GetBytes(owner.m_SteamID).CopyTo(data, 4);
            jpeg.CopyTo(data, Header);
            var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                var id = new SteamNetworkingIdentity();
                id.SetSteamID(to);
                var result = SteamNetworkingMessages.SendMessageToUser(ref id, handle.AddrOfPinnedObject(), (uint)data.Length,
                    Constants.k_nSteamNetworkingSend_Reliable | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession, Channel);
                if (result != EResult.k_EResultOK) Plugin.Log.LogWarning($"Photo to {SteamLobby.Name(to)} failed: {result}");
            }
            finally { handle.Free(); }
        }

        /// <summary>Called every frame.</summary>
        public static void Poll()
        {
            if (_sessionRequest == null) return;
            int n = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, Inbox, Inbox.Length);
            for (int i = 0; i < n; i++)
            {
                try
                {
                    var msg = SteamNetworkingMessage_t.FromIntPtr(Inbox[i]);
                    var sender = msg.m_identityPeer.GetSteamID();
                    if (msg.m_cbSize <= Header || SteamLobby.Find(sender) == null) continue;
                    var owner = new CSteamID((ulong)Marshal.ReadInt64(msg.m_pData + 4));
                    // Only the host passes on other people's photos.
                    if (owner != sender && sender != SteamLobby.Owner) continue;
                    var jpeg = new byte[msg.m_cbSize - Header];
                    Marshal.Copy(msg.m_pData + Header, jpeg, 0, jpeg.Length);
                    Received?.Invoke(owner, Marshal.ReadInt32(msg.m_pData), jpeg);
                }
                catch (Exception e) { Plugin.Log.LogError("Bad photo message: " + e); }
                finally { SteamNetworkingMessage_t.Release(Inbox[i]); }
            }
        }

        /// <summary>Shrink a saved photo to a small JPEG for sending, and return it as a texture too.</summary>
        public static byte[] Compress(byte[] png, out Texture2D texture)
        {
            var full = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            full.LoadImage(png);
            // Keep the photo's own shape: shrink to fit the box, never squash it to the box.
            float scale = Mathf.Min(1f, Mathf.Min(Width / (float)full.width, Height / (float)full.height));
            int w = Mathf.Max(1, Mathf.RoundToInt(full.width * scale)), h = Mathf.Max(1, Mathf.RoundToInt(full.height * scale));
            Plugin.Log.LogInfo($"Photo {full.width}x{full.height} sent as {w}x{h}.");
            var rt = RenderTexture.GetTemporary(w, h);
            Graphics.Blit(full, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            texture = new Texture2D(w, h, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            UnityEngine.Object.Destroy(full);
            var jpeg = texture.EncodeToJPG(Quality);
            texture.Apply(false, makeNoLongerReadable: true); // upload once; keep no CPU copy for the rest of the match
            return jpeg;
        }

        public static Texture2D Decode(byte[] jpeg)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            if (tex.LoadImage(jpeg, markNonReadable: true)) return tex;
            UnityEngine.Object.Destroy(tex);
            return null;
        }
    }
}
