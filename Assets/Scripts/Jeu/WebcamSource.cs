using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

/// Source d'images webcam pour GodzillaDetector, avec la même interface que WebCamTexture
/// (width, height, didUpdateThisFrame, GetPixels32, Play, Stop).
///
/// Deux modes :
///  - ffmpeg (par défaut s'il est installé) : un programme ffmpeg lit la webcam et nous envoie
///    les images brutes (RGBA) par un « tuyau ». Plus fiable : dans le Build, le module webcam
///    de Unity perdait le flux après quelques images (« Could not connect pins »).
///  - Unity (secours) : WebCamTexture classique.
public class WebcamSource
{
    readonly WebCamTexture unityCam;

    // --- mode ffmpeg ---
    readonly string ffmpegPath, ffmpegArgs;
    readonly int w, h;
    Process proc;
    Thread reader;
    volatile bool running;
    byte[] back, front;            // back = rempli par le thread, front = lu par le jeu
    readonly object swapLock = new object();
    int latestId, consumedId, polledFrame = -1;
    bool updated, texDirty;
    Texture2D tex;

    public bool IsFfmpeg => unityCam == null;

    public WebcamSource(WebCamTexture cam) { unityCam = cam; }

    WebcamSource(string exe, string args, int width, int height)
    {
        ffmpegPath = exe; ffmpegArgs = args; w = width; h = height;
    }

    /// Webcam lue par ffmpeg. mjpeg = format compressé de la webcam (plus d'images/s en 1280x720).
    public static WebcamSource Ffmpeg(string device, int width, int height, int fps, bool mjpeg)
    {
        string exe = FindFfmpeg();
        if (exe == null) return null;
        KillOrphans();
        string args = "-hide_banner -loglevel error -f dshow -rtbufsize 64M " +
                      (mjpeg ? "-vcodec mjpeg " : "") +
                      $"-video_size {width}x{height} -framerate {fps} -i video=\"{device}\" " +
                      "-vf vflip -f rawvideo -pix_fmt rgba -"; // vflip : même sens que WebCamTexture (1re ligne = bas)
        return new WebcamSource(exe, args, width, height);
    }

    // Si le jeu a été fermé brutalement (plantage, Gestionnaire des tâches), son ffmpeg tourne
    // encore et garde la webcam : on le ferme au 1er lancement.
    static bool orphansKilled;
    static void KillOrphans()
    {
        if (orphansKilled) return;
        orphansKilled = true;
        foreach (var p in Process.GetProcessesByName("ffmpeg"))
            try { p.Kill(); p.WaitForExit(1000); } catch (Exception) { }
    }

    /// ffmpeg.exe à côté du jeu, sinon dans le PATH, sinon dans le dossier winget.
    public static string FindFfmpeg()
    {
        try
        {
            string local = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? "", "ffmpeg.exe");
            if (File.Exists(local)) return local;
            foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                if (dir.Length == 0) continue;
                string p = Path.Combine(dir.Trim('"'), "ffmpeg.exe");
                if (File.Exists(p)) return p;
            }
            string winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "Microsoft", "WinGet", "Packages");
            if (Directory.Exists(winget))
                foreach (var d in Directory.GetDirectories(winget, "*FFmpeg*"))
                {
                    var found = Directory.GetFiles(d, "ffmpeg.exe", SearchOption.AllDirectories);
                    if (found.Length > 0) return found[0];
                }
        }
        catch (Exception e) { UnityEngine.Debug.LogWarning("Recherche de ffmpeg : " + e.Message); }
        return null;
    }

    public int width => unityCam != null ? unityCam.width : (latestId > 0 ? w : 16);
    public int height => unityCam != null ? unityCam.height : (latestId > 0 ? h : 16);
    public bool isPlaying => unityCam != null ? unityCam.isPlaying : running;

    public bool didUpdateThisFrame
    {
        get { if (unityCam != null) return unityCam.didUpdateThisFrame; Poll(); return updated; }
    }

    public Texture texture
    {
        get
        {
            if (unityCam != null) return unityCam;
            Poll();
            if (front == null) return null;
            if (tex == null) tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            if (texDirty) { tex.LoadRawTextureData(front); tex.Apply(false); texDirty = false; }
            return tex;
        }
    }

    public void GetPixels32(Color32[] dst)
    {
        if (unityCam != null) { unityCam.GetPixels32(dst); return; }
        Poll();
        if (front == null) return;
        MemoryMarshal.Cast<byte, Color32>(front.AsSpan()).Slice(0, Math.Min(dst.Length, w * h)).CopyTo(dst);
    }

    // Une fois par image du jeu : prend la dernière image reçue de ffmpeg, s'il y en a une nouvelle.
    void Poll()
    {
        if (Time.frameCount == polledFrame) return;
        polledFrame = Time.frameCount;
        updated = false;
        lock (swapLock)
        {
            if (latestId != consumedId)
            {
                var t = front; front = back; back = t ?? new byte[w * h * 4];
                consumedId = latestId;
                updated = true; texDirty = true;
            }
        }
    }

    public void Play()
    {
        if (unityCam != null) { unityCam.Play(); return; }
        Stop();
        try
        {
            proc = new Process();
            proc.StartInfo = new ProcessStartInfo(ffmpegPath, ffmpegArgs)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            proc.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) UnityEngine.Debug.LogWarning("ffmpeg : " + e.Data); };
            proc.Start();
            proc.BeginErrorReadLine();
            running = true;
            reader = new Thread(ReadLoop) { IsBackground = true, Name = "Webcam ffmpeg" };
            reader.Start();
        }
        catch (Exception e)
        {
            running = false;
            UnityEngine.Debug.LogWarning("Impossible de lancer ffmpeg : " + e.Message);
        }
    }

    void ReadLoop()
    {
        int size = w * h * 4;
        var buf = new byte[size];
        var stream = proc.StandardOutput.BaseStream;
        try
        {
            while (running)
            {
                int got = 0;
                while (got < size)
                {
                    int n = stream.Read(buf, got, size - got);
                    if (n <= 0) { running = false; return; } // ffmpeg s'est arrêté
                    got += n;
                }
                lock (swapLock)
                {
                    if (back == null || back.Length != size) back = new byte[size];
                    Buffer.BlockCopy(buf, 0, back, 0, size);
                    latestId++;
                }
            }
        }
        catch (Exception) { running = false; }
    }

    public void Stop()
    {
        if (unityCam != null) { unityCam.Stop(); return; }
        running = false;
        try { if (proc != null && !proc.HasExited) proc.Kill(); } catch (Exception) { }
        proc = null;
    }

    /// Arrête et libère tout (à appeler au lieu de Destroy).
    public void Release()
    {
        Stop();
        if (unityCam != null) UnityEngine.Object.Destroy(unityCam);
        if (tex != null) UnityEngine.Object.Destroy(tex);
    }
}
