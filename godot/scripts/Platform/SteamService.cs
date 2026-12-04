using System;
using Godot;

namespace OneBrain.Godot.Platform
{
    /// <summary>
    /// Steam integration (Facepunch.Steamworks). Everything here is optional: if Steam is not running,
    /// no App ID is configured, or the native library is missing (Linux / macOS builds for now), every
    /// call is a silent no-op and the game plays exactly the same.
    ///
    /// Setup: put your App ID in <see cref="AppId"/> (or a STEAM_APP_ID environment variable); for local
    /// testing without the Steam client launching the game, a steam_appid.txt with the ID next to the exe.
    /// Achievement API names must match the ones created in the Steamworks partner site (see Docs/Steam.md).
    /// </summary>
    public static class SteamService
    {
        /// <summary>0 = not configured. 480 is Valve's public test app (Spacewar).</summary>
        public static uint AppId = 0;
        public static bool Ready { get; private set; }
        public static string PersonaName { get; private set; } = "";
        public static string Status { get; private set; } = "Steam: off";

        public static class Achievements
        {
            public const string FirstSoup = "ACH_FIRST_SOUP";          // win a match as Crew
            public const string Impostor = "ACH_PERFECT_SABOTEUR";     // win as the Saboteur without being voted out
            public const string Detective = "ACH_CAUGHT_THEM";         // vote out the Saboteur
            public const string SoloChef = "ACH_PRACTICE_CLEAR";       // clear the Practice kitchen
            public const string SpeedChef = "ACH_PRACTICE_SPEEDRUN";   // clear Practice in under 4 minutes
            public const string Butterfingers = "ACH_BUTTERFINGERS";   // drop 10 things in one match
        }

        public static void Init()
        {
            var env = System.Environment.GetEnvironmentVariable("STEAM_APP_ID");
            if (AppId == 0 && uint.TryParse(env, out var id)) AppId = id;
            if (AppId == 0) { Status = "Steam: no App ID configured"; return; }
            if (OS.GetName() != "Windows") { Status = "Steam: Windows build only for now"; return; }
            try
            {
                Steamworks.SteamClient.Init(AppId, true);
                Ready = Steamworks.SteamClient.IsValid;
                PersonaName = Ready ? Steamworks.SteamClient.Name : "";
                Status = Ready ? "Steam: signed in as " + PersonaName : "Steam: not running";
            }
            catch (Exception e)
            {
                Ready = false;
                Status = "Steam: unavailable (" + e.GetType().Name + ")";
            }
        }

        public static void Unlock(string apiName)
        {
            if (!Ready) return;
            try
            {
                var a = new Steamworks.Data.Achievement(apiName);
                if (!a.State) a.Trigger(true);
            }
            catch (Exception e) { GD.PushWarning("Steam achievement " + apiName + ": " + e.Message); }
        }

        /// <summary>Text in the Steam friends list, e.g. "In a match - Cooking". Keys must exist in the rich presence localisation file.</summary>
        public static void Presence(string status)
        {
            if (!Ready) return;
            try { Steamworks.SteamFriends.SetRichPresence("steam_display", "#Status"); Steamworks.SteamFriends.SetRichPresence("status", status); }
            catch (Exception) { }
        }

        public static void Shutdown()
        {
            if (!Ready) return;
            try { Steamworks.SteamClient.Shutdown(); } catch (Exception) { }
            Ready = false;
        }
    }
}
