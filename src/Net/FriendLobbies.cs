using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace DressmakerVersus.Net
{
    internal class FriendLobby
    {
        public CSteamID friend;
        public CSteamID lobby;
        public string name;
        /// <summary>Plugin version the lobby host runs; empty until Steam has sent the lobby data.</summary>
        public string version;
        /// <summary>Who's in the match the lobby is playing; empty when no match is running.</summary>
        public List<CSteamID> seated;
    }

    /// <summary>Friends who are in a Dressmaker lobby right now, and their Steam avatars.</summary>
    internal static class FriendLobbies
    {
        private static readonly Dictionary<ulong, Texture2D> Avatars = new Dictionary<ulong, Texture2D>();
        private static readonly HashSet<ulong> Requested = new HashSet<ulong>();

        public static List<FriendLobby> Find()
        {
            var list = new List<FriendLobby>();
            if (!SteamLobby.Ready) return list;
            var app = SteamUtils.GetAppID();
            int n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
            for (int i = 0; i < n; i++)
            {
                var id = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                if (!SteamFriends.GetFriendGamePlayed(id, out var game)) continue;
                if (game.m_gameID.AppID() != app || !game.m_steamIDLobby.IsValid()) continue;
                var lobby = game.m_steamIDLobby;
                if (Requested.Add(lobby.m_SteamID)) SteamMatchmaking.RequestLobbyData(lobby);
                list.Add(new FriendLobby
                {
                    friend = id,
                    lobby = lobby,
                    name = SteamFriends.GetFriendPersonaName(id),
                    version = SteamMatchmaking.GetLobbyData(lobby, SteamLobby.DataVersion),
                    seated = SteamLobby.Seated(lobby),
                });
            }
            list.Sort((a, b) => string.Compare(a.name, b.name, System.StringComparison.OrdinalIgnoreCase));
            return list;
        }

        /// <summary>Medium (64px) avatar, or null while Steam is still downloading it.</summary>
        public static Texture2D Avatar(CSteamID id)
        {
            if (Avatars.TryGetValue(id.m_SteamID, out var cached) && cached != null) return cached;
            int handle = SteamFriends.GetMediumFriendAvatar(id);
            if (handle <= 0 || !SteamUtils.GetImageSize(handle, out uint w, out uint h) || w == 0) return null;
            var rgba = new byte[w * h * 4];
            if (!SteamUtils.GetImageRGBA(handle, rgba, rgba.Length)) return null;

            // Steam rows run top to bottom; Unity textures bottom to top.
            var flipped = new byte[rgba.Length];
            int row = (int)w * 4;
            for (int y = 0; y < h; y++)
                System.Buffer.BlockCopy(rgba, y * row, flipped, ((int)h - 1 - y) * row, row);

            var tex = new Texture2D((int)w, (int)h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            tex.LoadRawTextureData(flipped);
            tex.Apply();
            Avatars[id.m_SteamID] = tex;
            return tex;
        }
    }
}
