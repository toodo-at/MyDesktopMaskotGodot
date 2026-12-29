using System;
using System.IO;
using Godot;
using MyDesktopMaskot.Core;

/// <summary>音声再生を単一の要求が所有する。PCM の短区間の音量を開口量に変換する。</summary>
internal sealed class Sound(AudioStreamPlayer player, Journal log)
{
    private byte[] samples;
    private string cachedPath;
    private AudioStreamWav cached;
    internal void Preload(Preferences config)
    {
        cached = null;
        cachedPath = null;
        if (config.AudioMode == "Off" || !config.Media.TryGetValue("chime", out var relative)) return;
        try
        {
            cachedPath = Desktop.Resolve(relative);
            if (File.Exists(cachedPath) && new FileInfo(cachedPath).Length <= 32 * 1024 * 1024)
                cached = AudioStreamWav.LoadFromFile(cachedPath);
        }
        catch (Exception ex) { log.Warn(ex.Message); }
    }
    public bool Playing => player.Playing;
    public void Stop() { player.Stop(); player.Stream = null; samples = null; }
    public void Apply(Preferences config)
    {
        if (config.Volume == 0 || config.AudioMode == "Off") Stop();
        else player.VolumeDb = Mathf.LinearToDb(config.Volume / 100f);
    }
    public void Start(PresentationRequest request, Preferences config)
    {
        Stop();
        var audio = request.Payload?.Audio;
        var id = audio?.IsSpecified == true ? audio.value : request.Voice;
        if (audio?.IsCleared == true || string.IsNullOrEmpty(id) || config.AudioMode == "Off" || config.Volume == 0) return;
        try
        {
            AudioStreamWav clip = null;
            if (config.Media.TryGetValue(id, out var relative))
            {
                var path = Desktop.Resolve(relative);
                if (cached != null && path == cachedPath) clip = cached;
                else if (File.Exists(path) && new FileInfo(path).Length <= 32 * 1024 * 1024)
                    clip = AudioStreamWav.LoadFromFile(path);
            }
            if (clip == null)
            {
                log.Warn("音声なし " + id);
                if (config.AudioMode == "ClipOnly") return;
                byte[] pcm = new byte[9600];
                for (int i = 0; i < 4800; i++)
                    BitConverter.TryWriteBytes(pcm.AsSpan(i * 2), (short)(6000 * Math.Sin(i * Math.Tau * 660 / 24000) * Math.Sin(i * Math.PI / 4800)));
                clip = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = 24000, Data = pcm };
            }
            clip.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
            samples = clip.Data;
            player.Stream = clip;
            player.VolumeDb = Mathf.LinearToDb(config.Volume / 100f);
            player.Play();
        }
        catch (Exception e) { log.Warn(e.Message); Stop(); }
    }
    public float Mouth()
    {
        if (!Playing || player.Stream is not AudioStreamWav clip || samples == null) return 0;
        int channels = clip.Stereo ? 2 : 1;
        int step = clip.Format == AudioStreamWav.FormatEnum.Format16Bits ? 2 : 1;
        int start = Math.Max(0, (int)(player.GetPlaybackPosition() * clip.MixRate)) * step * channels;
        int end = Math.Min(samples.Length, start + clip.MixRate / 30 * channels * step);
        float peak = 0;
        for (int i = start; i + step <= end; i += step)
            peak = Math.Max(peak, Math.Abs(step == 2 ? BitConverter.ToInt16(samples, i) / 32768f : (sbyte)samples[i] / 128f));
        return Math.Min(1, peak * 3);
    }
}
