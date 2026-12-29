using Jularr.Backend.Data;
using Jularr.Backend.Data.Logic.Media;

namespace Jularr.Backend.Logic.Media
{
    // The shelves of one statement as constants: a shelf is a row of typed parameters of its own, so the planner knows its values,
    // drops the lists the shelf is not and reads the one index that fits. Read from a set (JSON) instead, it guesses and reads the whole catalog.
    // The statement must stay unprepared: a generic plan would not know the values either.
    internal sealed class ExternalWorkShelfSql(IReadOnlyList<ExternalWorkShelfData> shelves) : ISqlParameterSource
    {
        // The one list of a shelf's columns, for the statement and its parameters.
        private static readonly Column[] Columns =
        [
            Of("Shelf", shelf => shelf.Shelf),
            Of("Namespace", shelf => shelf.Namespace),
            Of("MediaTypeId", shelf => shelf.MediaTypeId),
            Of("MediaSubtypeId", shelf => shelf.MediaSubtypeId),
            Of("Feed", shelf => shelf.Feed),
            Of("Sort", shelf => shelf.Sort),
            Of("Genres", shelf => shelf.Genres),
            Of("ExcludedGenres", shelf => shelf.ExcludedGenres),
            Of("MinimumRating", shelf => shelf.MinimumRating),
            Of("Tags", shelf => shelf.Tags),
            Of("Formats", shelf => shelf.Formats),
            Of("Statuses", shelf => shelf.Statuses),
            Of("Sources", shelf => shelf.Sources),
            Of("Sites", shelf => shelf.Sites),
            Of("Country", shelf => shelf.Country),
            Of("Season", shelf => shelf.Season),
            Of("YearFrom", shelf => shelf.YearFrom),
            Of("YearTo", shelf => shelf.YearTo),
            Of("EpisodesFrom", shelf => shelf.EpisodesFrom),
            Of("EpisodesTo", shelf => shelf.EpisodesTo),
            Of("ChaptersFrom", shelf => shelf.ChaptersFrom),
            Of("ChaptersTo", shelf => shelf.ChaptersTo),
            Of("VolumesFrom", shelf => shelf.VolumesFrom),
            Of("VolumesTo", shelf => shelf.VolumesTo),
            Of("DurationFrom", shelf => shelf.DurationFrom),
            Of("DurationTo", shelf => shelf.DurationTo),
            Of("Adult", shelf => shelf.Adult),
            Of("GermanDub", shelf => shelf.GermanDub),
            Of("AnyGenres", shelf => shelf.AnyGenres),
            Of("Sharing", shelf => shelf.Sharing),
            Of("Unseen", shelf => shelf.Unseen),
            Of("FromFeeds", shelf => shelf.FromFeeds),
            Of("Stored", shelf => shelf.Stored),
            Of("TasteScope", shelf => shelf.TasteScope),
            Of("TasteRank", shelf => shelf.TasteRank)
        ];

        public int Count => shelves.Count;

        // One shelf's row. A plain subquery without FROM, OFFSET, LIMIT or functions, so it is pulled up and its values fold.
        public static string Row(int index) =>
            "(SELECT " + string.Join(", ", Columns.Select(column => $"@{column.Name}{index}::{column.SqlType} AS \"{column.Name}\"")) + ")";

        public void AddTo(SqlParams parameters)
        {
            for (var index = 0; index < shelves.Count; index++)
            {
                foreach (var column in Columns)
                {
                    column.Add(parameters, column.Name + index, shelves[index]);
                }
            }
        }

        private static Column Of<T>(string name, Func<ExternalWorkShelfData, T> value) =>
            new(name, SqlType(Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T)), (parameters, parameter, shelf) => parameters.Add(parameter, value(shelf)));

        private static string SqlType(Type type) =>
            type == typeof(int) ? "integer"
            : type == typeof(short) ? "smallint"
            : type == typeof(bool) ? "boolean"
            : type == typeof(decimal) ? "numeric"
            : type == typeof(string) ? "text"
            : type == typeof(int[]) ? "integer[]"
            : type == typeof(short[]) ? "smallint[]"
            : throw new NotSupportedException($"No shelf column type for {type.Name}.");

        private sealed record Column(string Name, string SqlType, Action<SqlParams, string, ExternalWorkShelfData> Add);
    }
}
