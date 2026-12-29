using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using Jularr.Backend.Data.Enums.Library;
using Jularr.Backend.Data.Enums.Playback;
using Jularr.Backend.Data.Logic.Playback;
using Jularr.Backend.Logic.Media;

namespace Jularr.Backend.Logic.Playback
{
    // Audio and subtitle choices: embedded streams by index, subtitle files beside the media by their stored file.
    internal static partial class PlaybackTracks
    {
        public const long MaximumSubtitleBytes = 10L * 1024 * 1024;

        private static readonly HashSet<string> TextCodecs = new(StringComparer.OrdinalIgnoreCase) { "subrip", "srt", "ass", "ssa", "webvtt", "mov_text", "text" };

        [GeneratedRegex(@"(\d{1,2}):(\d{2}):(\d{2}),(\d{3})")]
        private static partial Regex SrtTime();

        [GeneratedRegex(@"^([a-z]{2,3})(-[a-z]{2})?$", RegexOptions.IgnoreCase)]
        private static partial Regex LanguageTag();

        // An ASS drawing: "m x y" and at least one more command with its points.
        [GeneratedRegex(@"(?<!\w)m(?: +-?\d+(?:\.\d+)?){2,}(?: *(?:[mnlbsp](?: +-?\d+(?:\.\d+)?)+|c\b))+")]
        private static partial Regex Drawing();

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex CueTag();

        static PlaybackTracks()
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static string StreamKey(int streamIndex) => "s" + streamIndex.ToString(CultureInfo.InvariantCulture);

        public static string FileKey(long storedFileId) => "f" + storedFileId.ToString(CultureInfo.InvariantCulture);

        // "s3" names embedded stream 3, "f12" the subtitle file 12.
        public static (int? StreamIndex, long? StoredFileId) ParseKey(string key) =>
            key.Length > 1 && key[0] == 's' && int.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var stream) ? (stream, null)
            : key.Length > 1 && key[0] == 'f' && long.TryParse(key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var file) ? (null, file)
            : throw new KeyNotFoundException("The subtitle was not found.");

        // The audio track in the wanted language, the file's default one when it has none (or none is wanted).
        public static PlaybackChoiceTrack? ChooseAudio(IReadOnlyList<PlaybackChoiceTrack> tracks, string? language)
        {
            var audio = tracks.Where(track => track.Type == MediaTrackType.Audio).ToList();
            var fallback = audio.FirstOrDefault(track => track.IsDefault) ?? audio.FirstOrDefault();
            return language is null ? fallback : audio.Where(track => Language(track) == language).OrderByDescending(track => track.IsDefault).FirstOrDefault() ?? fallback;
        }

        // Subtitles by mode: none, forced ones, a full track, or a full track only while the audio is foreign; a language without a track shows none.
        public static PlaybackChoiceTrack? ChooseSubtitle(IReadOnlyList<PlaybackChoiceTrack> tracks, PlaybackChoiceData preference, PlaybackChoiceTrack? audio)
        {
            var language = preference.SubtitleLanguage ?? preference.ProfileLanguage;
            var subtitles = tracks.Where(track => track.Type == MediaTrackType.Subtitle && Language(track) == language).ToList();
            var forced = subtitles.FirstOrDefault(track => track.IsForced);
            var full = subtitles.FirstOrDefault(track => !track.IsForced) ?? forced;

            // An unknown audio language is not foreign.
            var foreign = Language(audio) is { } spoken && spoken != language;
            return preference.SubtitleModeTypeId switch
            {
                SubtitleMode.Off => null,
                SubtitleMode.ForcedOnly => forced,
                SubtitleMode.Always => full,
                _ => foreign ? full : forced
            };
        }

        // The track that fits a remembered choice: the same language and forced or full; among several the styled or plain one as chosen, else the first.
        public static PlaybackChoiceTrack? ChooseRemembered(IReadOnlyList<PlaybackChoiceTrack> tracks, string? language, bool isForced, bool isStyled, string? except = null) =>
            tracks.Where(track => track.Type == MediaTrackType.Subtitle && track.Key != except && Language(track) == language && track.IsForced == isForced)
                .OrderBy(track => track.IsStyled != isStyled).FirstOrDefault();

        private static string? Language(PlaybackChoiceTrack? track) => LanguageCodes.ToTwoLetter(track?.Language);

        // Image subtitles need burning in, which no plan offers yet.
        public static bool IsText(string? codec) => codec is not null && TextCodecs.Contains(codec);

        // PGS and VobSub: pictures of text, which only a player that draws them can show.
        public static bool IsPicture(string? codec) => codec is not null && (codec.Equals("hdmv_pgs_subtitle", StringComparison.OrdinalIgnoreCase) || codec.Equals("dvd_subtitle", StringComparison.OrdinalIgnoreCase));

        public static bool IsStyled(string? codec) => codec is not null && (codec.Equals("ass", StringComparison.OrdinalIgnoreCase) || codec.Equals("ssa", StringComparison.OrdinalIgnoreCase));

        public static bool IsStyledFile(string relativePath) => Path.GetExtension(relativePath).ToLowerInvariant() is ".ass" or ".ssa";

        public static bool IsTextFile(string relativePath) => Path.GetExtension(relativePath).ToLowerInvariant() is ".srt" or ".vtt" or ".ass" or ".ssa";

        // "Movie.de.forced.srt" is German and forced; only real language codes count.
        public static (string? Language, bool IsForced) Describe(string relativePath)
        {
            var parts = Path.GetFileNameWithoutExtension(relativePath).Split('.');
            var tags = parts.Skip(1).Reverse().Take(3).Select(part => part.ToLowerInvariant()).ToArray();
            var language = tags.FirstOrDefault(tag => LanguageTag().Match(tag) is { Success: true } match && LanguageCodes.ToTwoLetter(match.Groups[1].Value) is not null);
            return (language, tags.Contains("forced"));
        }

        // "Movie.en.sdh.srt" or ".cc.": subtitles for the hard of hearing, which also write the sounds. Not "hi", which is Hindi.
        public static bool IsForTheHardOfHearing(string relativePath) =>
            Path.GetFileNameWithoutExtension(relativePath).Split('.').Skip(1).TakeLast(3).Any(part => part.ToLowerInvariant() is "sdh" or "cc");

        // SubRip to WebVTT: a header, two-digit hours and dotted milliseconds.
        public static string SrtToVtt(string srt) =>
            "WEBVTT\n\n" + SrtTime().Replace(srt.Replace("\r\n", "\n").TrimStart('﻿'),
                match => match.Groups[1].Value.PadLeft(2, '0') + ":" + match.Groups[2].Value + ":" + match.Groups[3].Value + "." + match.Groups[4].Value);

        // FFmpeg writes the drawings of an ASS subtitle into the WebVTT as if they were words; a cue that was only a drawing goes away.
        public static string WithoutDrawings(string vtt)
        {
            if (!Drawing().IsMatch(vtt)) return vtt;
            var cues = new List<string>();
            foreach (var cue in vtt.Split("\n\n"))
            {
                if (!Drawing().IsMatch(cue))
                {
                    cues.Add(cue);
                    continue;
                }

                // An emptied line has to go: a blank line would end the cue.
                var lines = cue.Split('\n')
                    .Select(line => (Text: Drawing().Replace(line, ""), Old: line))
                    .Where(line => line.Text == line.Old || !string.IsNullOrWhiteSpace(CueTag().Replace(line.Text, "")))
                    .Select(line => line.Text).ToList();
                if (lines.FindLastIndex(line => !string.IsNullOrWhiteSpace(line)) > lines.FindIndex(line => line.Contains("-->", StringComparison.Ordinal)))
                {
                    cues.Add(string.Join('\n', lines));
                }
            }

            return string.Join("\n\n", cues);
        }

        // A byte order mark decides; otherwise UTF-8, and older files are Windows-1252.
        public static string Decode(byte[] bytes)
        {
            if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return Encoding.GetEncoding(1252).GetString(bytes);
            }
        }
    }
}
