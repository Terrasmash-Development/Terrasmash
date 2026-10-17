# SPDX-License-Identifier: GPL-3.0-or-later
"""g71 stage-song loudness. Each control puts one rule back and songloudness must fail."""


def mutations():
    song = "Common/UI/Css/SongLoudness.cs"
    return [
        ("loudness-floor", "songloudness", song,
         "if (g < minGain) g = minGain; // g71-floor",
         "if (false) g = minGain; // g71-floor"),
        ("loudness-attenuate", "songloudness", song,
         "if (g > 1f) g = 1f; // g71-attenuate",
         "if (false) g = 1f; // g71-attenuate"),
        ("loudness-hook", "songloudness", song,
         "public static float WithSlider(float slider, float loudness) => slider * loudness; // g71-hook",
         "public static float WithSlider(float slider, float loudness) => slider; // g71-hook"),
        ("loudness-unity", "songloudness", song,
         "if (IsMenu(name, configuredMenuFile) || IsFanfare(name)) return false; // g71-unity",
         "if (false) return false; // g71-unity"),
        ("loudness-ref", "songloudness", song,
         "string file = string.IsNullOrWhiteSpace(configuredMenuFile) ? DefaultMenuFile : NameOf(configuredMenuFile); // g71-ref",
         "string file = DefaultMenuFile; // g71-ref"),
        ("loudness-cache", "songloudness", song,
         "if (e.Length == length && e.Ticks == ticks && e.Rms > 0d) // g71-cache",
         "if (e.Ticks == ticks && e.Rms > 0d) // g71-cache"),
        ("loudness-fade", "songloudness", song,
         "else if (cur > target) cur = Math.Max(target, cur - SongLoudness.FadePerFrame); // g71-fade",
         "else if (cur > target) cur = target; // g71-fade"),
        # g71b: the backlog must be queued, not measured on the caller. songloudness must fail.
        ("loudness-queue", "songloudness", song,
         "Enqueue(path, false); // g71b-queue",
         "Consider(path); // g71b-queue"),
        # g71b: a corrupt cache is rewritten. Leaving the bytes in place must fail.
        ("loudness-corrupt", "songloudness", song,
         "string rewrite = Write(file, CopyLines()); // g71b-corrupt",
         "string rewrite = null; // g71b-corrupt"),
        # g71b: unload drops the queue. Keeping it must fail.
        ("loudness-cancel", "songloudness", song,
         "_soon.Clear(); _later.Clear(); _queued.Clear(); // g71b-cancel",
         "System.Math.Max(_soon.Count, _later.Count); // g71b-cancel"),
        # g71b: the worker stays below the game thread. Normal priority must fail.
        ("loudness-priority", "songloudness", song,
         "public const ThreadPriority WorkerPriority = ThreadPriority.BelowNormal; // g71b-priority",
         "public const ThreadPriority WorkerPriority = ThreadPriority.Normal; // g71b-priority"),
        # g71c: unload joins the measure thread. Leaving it running must fail.
        ("loudness-join", "songloudness", song,
         "JoinWorker(worker); // g71c-join",
         "System.Math.Max(worker == null ? 0 : 1, 0); // g71c-join"),
    ]
