using Jularr.Integrations.Data.Media;

namespace Jularr.Backend.Logic.Library
{
    // A music file's quality from its own stream. The name is asked only where the stream says nothing.
    internal static class MusicFileQuality
    {
        public static string? Of(AudioTags? tags, string? named) => tags?.Codec switch
        {
            null => named,
            "flac" or "pcm" or "wavpack" => tags!.BitDepth > 16 ? "FLAC-24" : "FLAC",
            "alac" => "ALAC",
            "aac" => "AAC",
            "opus" => "OPUS",
            "mp3" => Mp3(tags!, named),
            _ => "AUDIO"
        };

        // A variable MP3 from about 220 kbit/s is V0; a quiet one averages less, which its name may settle.
        private static string Mp3(AudioTags tags, string? named) => tags.BitRate switch
        {
            null => named is "MP3-320" or "MP3-V0" ? named : "MP3",
            >= 315 => "MP3-320",
            >= 220 when tags.IsVariableBitRate => "MP3-V0",
            >= 170 when tags.IsVariableBitRate && named == "MP3-V0" => "MP3-V0",
            _ => "MP3"
        };
    }
}
