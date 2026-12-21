using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Overcharge
{
    /// <summary>
    /// Talks to the game's own Vercel API. The Claude key never touches the game: the browser calls /api/race-ai
    /// on the same site, and the server calls Claude. Survives scene reloads so a reply that arrives after the player
    /// pressed "Race again" is still applied to the next race. If the server can't be reached, the game uses simple
    /// built-in rules ("offline") so it never breaks.
    /// </summary>
    public class AiClient : MonoBehaviour
    {
        const string DefaultSite = "https://overdrive-racer.vercel.app"; // used outside the browser (Editor, test builds)
        static AiClient instance;

        static AiClient Instance
        {
            get
            {
                if (instance == null)
                {
                    var go = new GameObject("AiClient");
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<AiClient>();
                }
                return instance;
            }
        }

        /// <summary>Site origin: the page's own origin in the browser (same-origin API), else the live site.</summary>
        public static string Site()
        {
            if (Application.platform == RuntimePlatform.WebGLPlayer && !string.IsNullOrEmpty(Application.absoluteURL))
            {
                try { return new Uri(Application.absoluteURL).GetLeftPart(UriPartial.Authority); } catch { }
            }
            return DefaultSite;
        }

        /// <summary>Send the race summary; the callback always fires (with Claude's reply, the server fallback, or offline rules).</summary>
        public static void RequestRaceAi(RaceSummary summary, Action<AiResponse> done) => Instance.StartCoroutine(Instance.Post(summary, done));

        IEnumerator Post(RaceSummary summary, Action<AiResponse> done)
        {
            string json = JsonUtility.ToJson(summary);
            AiResponse result = null;
            using (var req = new UnityWebRequest(Site() + "/api/race-ai", "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 12;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    try { result = JsonUtility.FromJson<AiResponse>(req.downloadHandler.text); } catch { result = null; }
                }
                else Debug.LogWarning("[AI] race-ai request failed: " + req.error);
            }
            if (result == null || result.engineer == null || result.challenge == null || result.coach == null) result = Offline(summary);

            GameSession.ApplyAi(result);
            try { done?.Invoke(result); } catch (Exception e) { Debug.LogException(e); }
            yield return PostLog(summary, result.source);
        }

        // ---------------------------------------------------------------- logging
        IEnumerator PostLog(RaceSummary s, string aiSource)
        {
            var entry = new SessionLog
            {
                sessionId = GameSession.SessionId,
                device = Application.isMobilePlatform ? (Mathf.Min(Screen.width, Screen.height) > 900 ? "tablet" : "phone") : "desktop",
                car = s.car, result = GameSession.LastOutcome, position = s.finishPosition,
                duration = Mathf.Clamp(Time.realtimeSinceStartup, 0, 3600), aiSource = aiSource, errors = GameSession.ErrorCount,
            };
            using (var req = new UnityWebRequest(Site() + "/api/log", "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(entry)));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 8;
                yield return req.SendWebRequest();
            }
        }

        [Serializable]
        class SessionLog { public string sessionId, device, track = "neon_city", car, result, aiSource; public int position, errors; public float duration; }

        // -------------------------------------------------------- offline rules
        static AiResponse Offline(RaceSummary s)
        {
            var d = s.difficulty ?? new DifficultySettings();
            float step = s.finishPosition == 1 ? 0.03f : s.finishPosition >= 5 ? -0.04f : 0f;
            var ch = s.wallHits >= 3 ? new AiChallenge { type = "no_wall_hits_lap", lap = 2, text = "Drive lap 2 without touching a wall" }
                   : s.driftBoosts < 2 ? new AiChallenge { type = "drift_boosts_at_least", target = 2, text = "Land 2 drift boosts" }
                   : new AiChallenge { type = "overtakes_at_least", target = 3, text = "Overtake 3 rivals" };
            ch.source = "offline";
            return new AiResponse
            {
                source = "offline",
                engineer = new AiEngineer
                {
                    rivalSpeed = Mathf.Clamp(d.rivalSpeed + step, 0.8f, 1.05f), aggression = d.aggression, itemOdds = d.itemOdds,
                    reactionDelay = d.reactionDelay, source = "offline",
                    reason = step > 0 ? "You won, so the rivals are a little faster." : step < 0 ? "Tough race, so the rivals ease off a little." : "Close race, so the rivals stay the same.",
                },
                challenge = ch,
                coach = new AiCoach
                {
                    source = "offline", basedOn = new string[0],
                    tips = new[] { new AiTip { text = "The AI Coach could not be reached. Drift through the long corners for orange mini-turbos.", corner = "" } },
                },
            };
        }
    }
}
