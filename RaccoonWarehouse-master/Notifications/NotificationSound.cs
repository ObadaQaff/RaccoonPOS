using System.IO;
using System.Media;

namespace RaccoonWarehouse.Notifications
{
    /// <summary>Plays the chosen notification sound. The sounds are 16-bit PCM WAV files embedded from Assets/Sounds.</summary>
    internal static class NotificationSound
    {
        private const int WavHeaderLength = 44;

        // Kept while it plays: SoundPlayer.Play returns before the sound ends.
        private static SoundPlayer? _player;

        public static void Play(NotificationPreferences preferences)
        {
            try
            {
                Stop();
                if (!preferences.SoundOn)
                    return;

                if (preferences.Sound == NotificationPreferences.WindowsSound)
                {
                    SystemSounds.Asterisk.Play();
                    return;
                }

                using var file = System.Windows.Application.GetResourceStream(
                    new Uri($"/Assets/Sounds/{preferences.Sound}.wav", UriKind.Relative)).Stream;
                using var copy = new MemoryStream();
                file.CopyTo(copy);
                _player = new SoundPlayer(new MemoryStream(WithVolume(copy.ToArray(), preferences.Volume)));
                _player.Play();
            }
            catch
            {
                // Sound must never prevent the notification from being displayed.
            }
        }

        public static void Stop() => _player?.Stop();

        // SoundPlayer has no volume, so the samples themselves are scaled.
        private static byte[] WithVolume(byte[] wav, int volume)
        {
            for (var i = WavHeaderLength; i + 1 < wav.Length; i += 2)
            {
                var sample = (short)(BitConverter.ToInt16(wav, i) * Math.Clamp(volume, 0, 100) / 100);
                wav[i] = (byte)sample;
                wav[i + 1] = (byte)(sample >> 8);
            }

            return wav;
        }
    }
}
