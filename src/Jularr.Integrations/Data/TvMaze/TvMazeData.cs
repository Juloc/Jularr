namespace Jularr.Integrations.Data.TvMaze
{
    // One episode TVmaze knows the broadcast moment of: its numbers, the day in the broadcaster's own zone and the moment in UTC.
    internal sealed record TvMazeAirTime(int Season, int Episode, DateOnly AirDate, DateTimeOffset AirsAt);
}
