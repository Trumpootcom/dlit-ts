using Melanchall.DryWetMidi.Core;
using Melanchall.DryWetMidi.Multimedia;

namespace Smts.Core;

public static class MidiPlayback
{
    public static string[] Devices() => OutputDevice.GetAll().Select(device =>
    {
        using (device) return device.Name;
    }).ToArray();

    public static async Task PlayAsync(MidiFile file, string deviceName, CancellationToken cancellationToken)
    {
        using var device = OutputDevice.GetByName(deviceName);
        using var playback = file.GetPlayback(device);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        playback.Finished += (_, _) => finished.TrySetResult();
        playback.Start();
        try { await finished.Task.WaitAsync(cancellationToken); }
        finally { playback.Stop(); }
    }
}
