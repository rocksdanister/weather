using Avalonia.Platform;
using Drizzle.Common.Services;
using Drizzle.Models.Weather;
using Microsoft.Extensions.Logging;
using MiniAudioEx.Core.StandardAPI;
using System;
using System.Collections.Generic;
using System.IO;

namespace Drizzle.UI.Avalonia.Services;

/// <summary>
/// Weather ambient sound, same behaviour as UWP SoundService (MediaPlayer.)<para>
/// Uses miniaudio (MiniAudioExNET) for cross-platform playback, sounds are Ogg Vorbis (loops gapless.)</para>
/// </summary>
public class SoundService : ISoundService
{
    private readonly ILogger logger;
    private readonly AudioSource? source;
    // Decoded on the fly from memory, cached per file.
    private readonly Dictionary<string, AudioClip> clips = [];
    private string? currentAsset;
    private bool isPlaying;
    private bool isUserPaused;
    // Playback position when paused, miniaudio has no resume.
    private ulong pausedCursor;
    private bool disposedValue;

    public SoundService(ILogger<SoundService> logger)
    {
        this.logger = logger;

        try
        {
            AudioContext.Initialize(48000, 2);
            source = new AudioSource(1);
        }
        catch (Exception ex)
        {
            // No audio device, missing native library etc. Sound is optional so keep the app running.
            logger.LogError(ex, "Failed to initialize audio, weather sounds are disabled.");
        }
    }

    private bool _autoPause;
    public bool AutoPause
    {
        get => _autoPause;
        set
        {
            _autoPause = value;
            if (Volume > 0 && !isUserPaused)
                PlayInternal();
            else if (AutoPause && Volume == 0)
                PauseInternal();
        }
    }

    // Same default as MediaPlayer.
    private int _volume = 100;
    public int Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0, 100);
            ApplyVolume();
            if (AutoPause)
            {
                if (Volume > 0 && !isUserPaused)
                    PlayInternal();
                else
                    PauseInternal();
            }
        }
    }

    private bool _isMuted;
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            _isMuted = value;
            ApplyVolume();
        }
    }

    public void SetSource(WmoWeatherCode code, bool isDaytime)
    {
        var assets = isDaytime ? dayAudioAssets : nightAudioAssets;
        if (!assets.TryGetValue(code, out var asset))
        {
            logger.LogWarning("No sound for weather code {Code}", code);
            return;
        }

        // Skip if same audio source already loaded
        if (asset == currentAsset)
            return;

        var wasPlaying = isPlaying;
        PauseInternal();
        currentAsset = asset;
        pausedCursor = 0;
        if (wasPlaying)
            PlayInternal();
    }

    public void Play()
    {
        isUserPaused = false;
        if (AutoPause && Volume == 0)
            return;

        PlayInternal();
    }

    public void Pause()
    {
        isUserPaused = true;
        PauseInternal();
    }

    private void PlayInternal()
    {
        if (source is null || currentAsset is null || isPlaying)
            return;

        var clip = GetClip(currentAsset);
        if (clip is null)
            return;

        try
        {
            source.Play(clip);
            source.Loop = true;
            if (pausedCursor > 0)
                source.Cursor = pausedCursor;
            isPlaying = true;
            ApplyVolume();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to play {Asset}", currentAsset);
        }
    }

    private void PauseInternal()
    {
        if (source is null || !isPlaying)
            return;

        pausedCursor = source.Cursor;
        source.Stop();
        isPlaying = false;
    }

    private void ApplyVolume()
    {
        if (source is not null)
            source.Volume = IsMuted ? 0f : Volume / 100f;
    }

    private AudioClip? GetClip(string name)
    {
        if (clips.TryGetValue(name, out var clip))
            return clip;

        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Drizzle.UI.Avalonia/Assets/Sounds/{name}.ogg"));
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            clip = new AudioClip(memory.ToArray(), isUnique: true);
            clips.Add(name, clip);
            return clip;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load sound {Name}", name);
            return null;
        }
    }

    private static readonly IReadOnlyDictionary<WmoWeatherCode, string> dayAudioAssets = new Dictionary<WmoWeatherCode, string>()
    {
        { WmoWeatherCode.ClearSky, "forest" },
        { WmoWeatherCode.MainlyClear, "forest" },
        { WmoWeatherCode.PartlyCloudy, "wind" },
        { WmoWeatherCode.Overcast, "wind" },
        { WmoWeatherCode.Haze, "wind" },
        { WmoWeatherCode.Dust, "wind" },
        { WmoWeatherCode.Mist, "wind" },
        { WmoWeatherCode.Fog, "wind" },
        { WmoWeatherCode.DepositingRimeFog, "wind" },
        { WmoWeatherCode.LightDrizzle, "rain_light_2" },
        { WmoWeatherCode.ModerateDrizzle, "rain_light" },
        { WmoWeatherCode.DenseDrizzle, "rain" },
        { WmoWeatherCode.LightFreezingDrizzle, "rain_light" },
        { WmoWeatherCode.DenseFreezingDrizzle, "rain_freezing" },
        { WmoWeatherCode.SlightRain, "rain_light_2" },
        { WmoWeatherCode.ModerateRain, "rain_light" },
        { WmoWeatherCode.HeavyRain, "rain" },
        { WmoWeatherCode.LightFreezingRain, "rain_freezing" },
        { WmoWeatherCode.HeavyFreezingRain, "rain_freezing" },
        { WmoWeatherCode.SlightSnowFall, "snow" },
        { WmoWeatherCode.ModerateSnowFall, "snow" },
        { WmoWeatherCode.HeavySnowFall, "snow" },
        { WmoWeatherCode.SnowGrains, "rain_freezing" },
        { WmoWeatherCode.SlightRainShowers, "rain_light_2" },
        { WmoWeatherCode.ModerateRainShowers, "rain_light" },
        { WmoWeatherCode.ViolentRainShowers, "rain" },
        { WmoWeatherCode.SlightSnowShowers, "snow" },
        { WmoWeatherCode.HeavySnowShowers, "rain_freezing" },
        { WmoWeatherCode.Thunderstorm, "thunderstorm" },
        { WmoWeatherCode.ThunderstormLightHail, "rain_freezing_thunder" },
        { WmoWeatherCode.ThunderstormHeavyHail, "rain_freezing_thunder" }
    };

    private static readonly IReadOnlyDictionary<WmoWeatherCode, string> nightAudioAssets = new Dictionary<WmoWeatherCode, string>()
    {
        { WmoWeatherCode.ClearSky, "night" },
        { WmoWeatherCode.MainlyClear, "night" },
        { WmoWeatherCode.PartlyCloudy, "wind" },
        { WmoWeatherCode.Overcast, "wind" },
        { WmoWeatherCode.Haze, "wind" },
        { WmoWeatherCode.Dust, "wind" },
        { WmoWeatherCode.Mist, "wind" },
        { WmoWeatherCode.Fog, "wind" },
        { WmoWeatherCode.DepositingRimeFog, "wind" },
        { WmoWeatherCode.LightDrizzle, "rain_light_2" },
        { WmoWeatherCode.ModerateDrizzle, "rain_light" },
        { WmoWeatherCode.DenseDrizzle, "rain" },
        { WmoWeatherCode.LightFreezingDrizzle, "rain_light" },
        { WmoWeatherCode.DenseFreezingDrizzle, "rain_freezing" },
        { WmoWeatherCode.SlightRain, "rain_light_2" },
        { WmoWeatherCode.ModerateRain, "rain_light" },
        { WmoWeatherCode.HeavyRain, "rain" },
        { WmoWeatherCode.LightFreezingRain, "rain_freezing" },
        { WmoWeatherCode.HeavyFreezingRain, "rain_freezing" },
        { WmoWeatherCode.SlightSnowFall, "snow" },
        { WmoWeatherCode.ModerateSnowFall, "snow" },
        { WmoWeatherCode.HeavySnowFall, "snow" },
        { WmoWeatherCode.SnowGrains, "rain_freezing" },
        { WmoWeatherCode.SlightRainShowers, "rain_light_2" },
        { WmoWeatherCode.ModerateRainShowers, "rain_light" },
        { WmoWeatherCode.ViolentRainShowers, "rain" },
        { WmoWeatherCode.SlightSnowShowers, "snow" },
        { WmoWeatherCode.HeavySnowShowers, "rain_freezing" },
        { WmoWeatherCode.Thunderstorm, "thunderstorm" },
        { WmoWeatherCode.ThunderstormLightHail, "rain_freezing_thunder" },
        { WmoWeatherCode.ThunderstormHeavyHail, "rain_freezing_thunder" }
    };

    protected virtual void Dispose(bool disposing)
    {
        if (!disposedValue)
        {
            if (disposing)
            {
                source?.Stop();
                source?.Dispose();
                foreach (var clip in clips.Values)
                    clip.Dispose();
                clips.Clear();
                AudioContext.Deinitialize();
            }
            disposedValue = true;
        }
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }
}
