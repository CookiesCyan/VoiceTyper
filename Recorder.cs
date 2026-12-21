using NAudio.Wave;

namespace VoiceTyper;

static class Microphone
{
    public static string[] Names() =>
        [.. Enumerable.Range(0, WaveIn.DeviceCount).Select(i => WaveIn.GetCapabilities(i).ProductName).Distinct()];

    // Device -1 is the Windows default, also used when the chosen microphone is unplugged.
    public static WaveIn Open(string name) => new()
    {
        DeviceNumber = Enumerable.Range(0, WaveIn.DeviceCount)
            .FirstOrDefault(i => WaveIn.GetCapabilities(i).ProductName == name, -1),
        WaveFormat = new WaveFormat(16000, 16, 1),
        BufferMilliseconds = 50,
    };

    public static float Sample(byte[] buffer, int i) => (short)(buffer[i] | buffer[i + 1] << 8) / 32768f;
}

// Shows how loud the microphone is, without keeping any audio.
class MicMeter
{
    readonly WaveIn input;

    public MicMeter(string microphone, Action<float> level)
    {
        input = Microphone.Open(microphone);
        input.DataAvailable += (_, e) =>
        {
            var peak = 0f;
            for (var i = 0; i + 1 < e.BytesRecorded; i += 2) peak = Math.Max(peak, Math.Abs(Microphone.Sample(e.Buffer, i)));
            level(peak);
        };
        input.RecordingStopped += (_, _) => input.Dispose();
        input.StartRecording();
    }

    public void Stop() => input.StopRecording();
}

class Recorder(string microphone, double pauseSeconds)
{
    public const float SpeechLevel = 0.03f;
    const int MaxMs = 60_000, NoSpeechMs = 8_000;

    readonly List<float> samples = [];
    readonly WaveIn input = Microphone.Open(microphone);
    readonly TaskCompletionSource<float[]?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    int lastSpeech = -1;

    public event Action<float>? Level;

    // Null when nothing was said.
    public Task<float[]?> Record()
    {
        input.DataAvailable += (_, e) =>
        {
            var peak = 0f;
            for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
            {
                var value = Microphone.Sample(e.Buffer, i);
                samples.Add(value);
                peak = Math.Max(peak, Math.Abs(value));
            }
            Level?.Invoke(peak);

            var now = samples.Count / 16;
            if (peak > SpeechLevel) lastSpeech = now;
            var silent = lastSpeech >= 0 ? now - lastSpeech > pauseSeconds * 1000 : now > NoSpeechMs;
            if (silent || now > MaxMs) input.StopRecording();
        };
        input.RecordingStopped += (_, e) =>
        {
            input.Dispose();
            if (e.Exception is not null) result.TrySetException(e.Exception);
            else result.TrySetResult(lastSpeech >= 0 ? samples.ToArray() : null);
        };
        input.StartRecording();
        return result.Task;
    }

    public void Stop() => input.StopRecording();
}
