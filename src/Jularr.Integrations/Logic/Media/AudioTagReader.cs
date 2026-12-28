using System.Globalization;
using System.Text.RegularExpressions;
using Jularr.Integrations.Data.Media;

namespace Jularr.Integrations.Logic.Media
{
    // Reads the tags at the start and end of an audio file; an unreadable or untagged file has none.
    internal static partial class AudioTagReader
    {
        public static AudioTags? Read(string path)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return Read(Path.GetFileName(path), stream);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        // The name's extension tells TagLib the format; the stream must seek.
        public static AudioTags? Read(string name, Stream stream)
        {
            try
            {
                using var file = TagLib.File.Create(new StreamFile(name, stream), TagLib.ReadStyle.Average);
                var tag = file.Tag;
                var recording = tag.MusicBrainzTrackId?.Trim().ToLowerInvariant() is { } track && Mbid().IsMatch(track) ? track : null;
                var length = (long?)file.Properties?.Duration.TotalMilliseconds is { } milliseconds and > 0 ? milliseconds : (long?)null;
                var title = tag.Title?.Trim() is { Length: > 0 and <= 500 } value ? value : null;
                var releaseGroup = tag.MusicBrainzReleaseGroupId?.Trim().ToLowerInvariant() is { } id && Mbid().IsMatch(id) ? id : null;
                var properties = file.Properties;
                var audio = properties?.Codecs.FirstOrDefault(item => item is not null && (item.MediaTypes & TagLib.MediaTypes.Audio) != 0);
                var description = audio?.Description ?? "";
                var codec = audio is null ? null : Codec(audio.GetType().FullName, description);
                var bitRate = properties?.AudioBitrate is int rate and > 0 ? rate : (int?)null;
                return title is null && tag.Track == 0 && releaseGroup is null && recording is null && length is null && codec is null ? null
                    : new AudioTags(title, tag.Disc is > 0 and < 100 ? (int)tag.Disc : null, tag.Track is > 0 and < 1000 ? (int)tag.Track : null, releaseGroup, recording, length)
                    {
                        Codec = codec,
                        BitDepth = properties?.BitsPerSample is int bits and > 0 and <= 64 ? bits : null,
                        SampleRate = properties?.AudioSampleRate is int sampleRate and > 0 ? sampleRate : null,
                        BitRate = bitRate,
                        // Without a header that says so, a rate no constant MP3 has is an average.
                        IsVariableBitRate = codec == "mp3" && (description.Contains("VBR", StringComparison.Ordinal) || bitRate is { } average && !ConstantMp3Rates.Contains(average))
                    };
            }
            catch (Exception exception) when (exception is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException or UnauthorizedAccessException
                or ArgumentException or OverflowException)
            {
                return null;
            }
        }

        private static readonly int[] ConstantMp3Rates = [32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];

        private static string Codec(string? type, string description) => type switch
        {
            "TagLib.Flac.StreamHeader" => "flac",
            "TagLib.Mpeg.AudioHeader" => description.Contains("Layer 3", StringComparison.Ordinal) ? "mp3" : "other",
            "TagLib.Mpeg4.IsoAudioSampleEntry" => description.Contains("alac", StringComparison.Ordinal) ? "alac" : description.Contains("mp4a", StringComparison.Ordinal) ? "aac" : "other",
            "TagLib.Aac.AudioHeader" => "aac",
            "TagLib.Ogg.Codecs.Opus" => "opus",
            "TagLib.Ogg.Codecs.Vorbis" => "vorbis",
            "TagLib.Riff.WaveFormatEx" => description.Contains("PCM", StringComparison.Ordinal) ? "pcm" : "other",
            "TagLib.Aiff.StreamHeader" => "pcm",
            "TagLib.WavPack.StreamHeader" => "wavpack",
            _ => "other"
        };

        // The words an audio play carries as its genre.
        private static readonly string[] AudioPlayGenres = ["Hörspiel", "Audio play", "Audio drama", "Radio play"];

        // What an audiobook says about itself: the standard tags, plus named fields (MP4 freeform atoms, ID3 TXXX, Vorbis comments).
        public static AudiobookTags? ReadAudiobook(string name, Stream stream)
        {
            try
            {
                using var file = TagLib.File.Create(new StreamFile(name, stream), TagLib.ReadStyle.None);
                var tag = file.Tag;
                var apple = file.GetTag(TagLib.TagTypes.Apple) as TagLib.Mpeg4.AppleTag;
                var id3 = file.GetTag(TagLib.TagTypes.Id3v2) as TagLib.Id3v2.Tag;
                var xiph = file.GetTag(TagLib.TagTypes.Xiph) as TagLib.Ogg.XiphComment;

                string? Named(string field) => Clip(
                    apple is not null ? Freeform(apple, field)
                    : id3 is not null ? id3.GetFrames<TagLib.Id3v2.UserTextInformationFrame>()
                        .FirstOrDefault(frame => string.Equals(frame.Description, field, StringComparison.OrdinalIgnoreCase))?.Text.FirstOrDefault()
                    : xiph?.GetFirstField(field), 500);
                string? Frame(string id) => id3 is null ? null : TagLib.Id3v2.TextInformationFrame.Get(id3, id, false)?.Text.FirstOrDefault();

                var narratorValues = apple is not null ? apple.GetText("nrt") : [];
                if (narratorValues.Length == 0 && Named("NARRATOR") is { } named) narratorValues = [named];
                if (narratorValues.Length == 0 && xiph is null) narratorValues = tag.Composers;

                var publisher = Named("PUBLISHER") ?? (apple is not null ? apple.GetText("pub").FirstOrDefault() : Frame("TPUB"));
                var isbn = new string([.. (Named("ISBN") ?? "").Where(character => character is not ('-' or ' '))]).ToUpperInvariant();
                return new AudiobookTags(
                    Clip(tag.Album, 500),
                    Clip(string.Join(", ", tag.AlbumArtists.Length > 0 ? tag.AlbumArtists : tag.Performers), 500),
                    Clip(tag.Title, 500),
                    tag.Track is > 0 and < 1000 ? (int)tag.Track : null,
                    tag.Disc is > 0 and < 100 ? (int)tag.Disc : null,
                    tag.Genres.SelectMany(genre => genre.Split(';')).Any(genre => AudioPlayGenres.Contains(genre.Trim(), StringComparer.OrdinalIgnoreCase)),
                    Narrators(string.Join(';', narratorValues)),
                    Clip(Named("LANGUAGE") ?? Frame("TLAN"), 35),
                    Clip(publisher, 200),
                    tag.Year is >= 1000 and <= 2200 ? (int)tag.Year : null,
                    decimal.TryParse((Named("VOLUME") ?? Named("SERIES-PART"))?.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var volume)
                        && volume is > 0 and < 10000 ? volume : null,
                    IsbnForm().IsMatch(isbn) ? isbn : null,
                    int.TryParse(Named("ANILIST_ID"), NumberStyles.None, CultureInfo.InvariantCulture, out var aniListId) && aniListId > 0 ? aniListId : null);
            }
            catch (Exception exception) when (exception is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException or UnauthorizedAccessException
                or ArgumentException or OverflowException)
            {
                return null;
            }
        }

        private static string? Freeform(TagLib.Mpeg4.AppleTag apple, string field)
        {
            foreach (var box in apple)
            {
                if (box is TagLib.Mpeg4.AppleAnnotationBox && box.Children.OfType<TagLib.Mpeg4.AppleAdditionalInfoBox>().Any(info => info.BoxType == "name"
                    && string.Equals(info.Text?.Trim('\0'), field, StringComparison.OrdinalIgnoreCase)))
                {
                    return box.Children.OfType<TagLib.Mpeg4.AppleDataBox>().FirstOrDefault()?.Text;
                }
            }

            return null;
        }

        // "Anna (Erzählerin); Ben (Kai)". Without a semicolon, commas and slashes outside brackets separate names too.
        private static IReadOnlyList<AudiobookNarrator> Narrators(string value)
        {
            var narrators = new List<AudiobookNarrator>();
            foreach (var entry in value.Contains(';') ? value.Split(';') : NameSeparator().Split(value))
            {
                var match = NarratorCredit().Match(entry);
                var person = Clip(match.Success ? match.Groups["name"].Value : entry, 200);
                if (person is not null && narrators.Count < 100 && !narrators.Any(item => item.Name.Equals(person, StringComparison.OrdinalIgnoreCase)))
                {
                    narrators.Add(new AudiobookNarrator(person, match.Success ? Clip(match.Groups["credit"].Value, 200) : null));
                }
            }

            return narrators;
        }

        private static string? Clip(string? value, int length)
        {
            var text = value?.Trim(' ', '\t', '\r', '\n', '\0');
            return string.IsNullOrEmpty(text) ? null : text.Length <= length ? text : text[..length].TrimEnd();
        }

        // The picture the file carries itself (ID3 APIC, FLAC picture, MP4 covr): the front cover where the tags say which it is, else the first. None when it has no usable image.
        public static (byte[] Bytes, string ContentType)? ReadCover(string name, Stream stream)
        {
            try
            {
                using var file = TagLib.File.Create(new StreamFile(name, stream), TagLib.ReadStyle.None);
                var pictures = file.Tag.Pictures;
                var picture = pictures.FirstOrDefault(item => item.Type == TagLib.PictureType.FrontCover) ?? pictures.FirstOrDefault();
                if (picture is null || picture.Data.Count is 0 or > CoverClient.MaximumBytes)
                {
                    return null;
                }

                var bytes = picture.Data.Data;
                return CoverClient.Recognize(bytes) is { } type ? (bytes, type) : null;
            }
            catch (Exception exception) when (exception is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private sealed class StreamFile(string name, Stream stream) : TagLib.File.IFileAbstraction
        {
            public string Name => name;
            public Stream ReadStream => stream;
            public Stream WriteStream => throw new NotSupportedException();

            // The caller owns the stream.
            public void CloseStream(Stream closed)
            {
            }
        }

        [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
        private static partial Regex Mbid();

        [GeneratedRegex("^(?:[0-9]{9}[0-9X]|[0-9]{13})$")]
        private static partial Regex IsbnForm();

        [GeneratedRegex(@"[,/](?![^()]*\))")]
        private static partial Regex NameSeparator();

        [GeneratedRegex(@"^(?<name>[^()]*)\((?<credit>.*)\)\s*$")]
        private static partial Regex NarratorCredit();
    }
}
