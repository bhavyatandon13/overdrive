using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Overcharge
{
    /// <summary>
    /// Developer tool, off unless the game is started with "-demovideo". Records a full demo run for a video:
    /// the welcome screen, then a whole 3-lap race with the autopilot driving the player's kart (with the phone
    /// controls and the TILT button on screen, as on a phone), then the results screen with the AI Coach, Race
    /// Engineer and next challenge, then the feedback form. Every frame is saved as a JPG to "-framedir" at a fixed
    /// 30 fps (game time is locked to the frame rate, so the video plays at real speed however slowly frames are
    /// written), and the kart's steering for every frame goes to steer.csv, so the video can tilt a phone in sync.
    /// </summary>
    public class DemoRecorder : MonoBehaviour
    {
        public static bool Active;
        const int Fps = 30;
        const int MaxFrames = Fps * 60 * 6; // safety stop after 6 minutes of game time
        string dir;
        int frame;
        bool recording = true;
        KartController kart;
        float steerSmooth;
        readonly StringBuilder steer = new StringBuilder("frame,steer,drift\n");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            var args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-demovideo") < 0) return;
            Active = true;
            Time.captureFramerate = Fps;
            Application.runInBackground = true;
            Application.wantsToQuit += () => { Debug.Log("[DemoRecorder] quit requested at frame " + (Instance ? Instance.frame : -1) + "\n" + Environment.StackTrace); return true; };
            var go = new GameObject("DemoRecorder");
            DontDestroyOnLoad(go);
            var r = go.AddComponent<DemoRecorder>();
            Instance = r;
            int i = Array.IndexOf(args, "-framedir");
            r.dir = i >= 0 && i + 1 < args.Length ? args[i + 1] : Path.Combine(Application.dataPath, "frames");
            Directory.CreateDirectory(r.dir);
            r.StartCoroutine(r.Capture());
            r.StartCoroutine(r.Script());
        }
        static DemoRecorder Instance;

        void Update()
        {
            // Phone look: on-screen controls and the TILT button stay visible the whole time.
            TouchState.Visible = true;
        }

        IEnumerator Capture()
        {
            var eof = new WaitForEndOfFrame();
            while (recording && frame < MaxFrames)
            {
                yield return eof;
                var tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir, "f" + frame.ToString("00000") + ".jpg"), tex.EncodeToJPG(90));
                Destroy(tex);

                float s = kart != null ? kart.input.steer : 0f;
                steerSmooth = Mathf.Lerp(steerSmooth, s, 0.25f);
                bool d = kart != null && kart.Drifting;
                steer.Append(frame).Append(',').Append(steerSmooth.ToString("0.000", CultureInfo.InvariantCulture)).Append(',').Append(d ? 1 : 0).Append('\n');
                frame++;
                if (frame % 300 == 0)
                {
                    File.WriteAllText(Path.Combine(dir, "steer.csv"), steer.ToString());
                    Debug.Log("[DemoRecorder] frames " + frame);
                }
            }
            File.WriteAllText(Path.Combine(dir, "steer.csv"), steer.ToString());
            Debug.Log("[DemoRecorder] done, frames written: " + frame + (recording ? " (hit the safety limit)" : ""));
            Application.Quit();
        }

        IEnumerator Script()
        {
            while (RaceManager.Current == null) yield return null;
            var race = RaceManager.Current;

            // 1. Welcome screen for a few seconds, then press PLAY.
            yield return new WaitForSeconds(4f);
            var hud = FindFirstObjectByType<Hud>();
            if (hud != null) hud.SendMessage("StartRace", SendMessageOptions.DontRequireReceiver);

            // 2. Countdown, then the autopilot drives the player's kart for the whole race.
            while (race.state != RaceState.Racing) yield return null;
            var p = race.player;
            kart = p.GetComponent<KartController>();
            p.GetComponent<PlayerController>().enabled = false;
            var ai = p.GetComponent<AIDriver>();
            ai.personality = Personality.Aggressive; // drifts in the corners and fights for position
            ai.enabled = true;
            Debug.Log("[DemoRecorder] racing, autopilot on");

            bool finished = false;
            race.OnPlayerFinished += _ => finished = true;

            // Show Overdrive once on lap 2, for the effects.
            yield return new WaitForSeconds(55f);
            var items = p.GetComponent<KartItems>();
            if (items != null && !finished) { items.charge = 1f; items.TryOverdrive(); }

            while (!finished && race.state != RaceState.Finished) yield return null;
            Debug.Log("[DemoRecorder] race finished");

            // 3. Results: AI Coach, Race Engineer, next challenge, then the feedback form.
            yield return new WaitForSeconds(16f);
            recording = false;
        }
    }
}
