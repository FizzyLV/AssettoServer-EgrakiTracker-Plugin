using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using Serilog;

namespace EgrakiTracker;

public class EgrakiScoreRepository
{
    private readonly string _connectionString;

    public EgrakiScoreRepository(string dbPath = "egraki_tracker.db")
    {
        var fullPath = Path.GetFullPath(dbPath);
        _connectionString = $"Data Source={fullPath}";
        EnsureCreated();
    }

    private void EnsureCreated()
    {
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Scores (
                SteamId TEXT PRIMARY KEY,
                Username TEXT NOT NULL,
                TopScore INTEGER NOT NULL
            );
        """;
        command.ExecuteNonQuery();
    }

    // Upserts a player's score. Username is always refreshed to whatever they're
    // currently connected as (a SteamID can rename between sessions), while
    // TopScore only ever goes up — MAX() means a lower run never overwrites
    // an existing personal best.
    public void SaveTopScore(ulong steamId, string username, int score)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO Scores (SteamId, Username, TopScore)
                VALUES ($steamId, $username, $score)
                ON CONFLICT(SteamId) DO UPDATE SET
                    Username = excluded.Username,
                    TopScore = MAX(Scores.TopScore, excluded.TopScore);
            """;
            command.Parameters.AddWithValue("$steamId", steamId.ToString());
            command.Parameters.AddWithValue("$username", username);
            command.Parameters.AddWithValue("$score", score);
            command.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "EgrakiTracker: failed to save score for SteamID {SteamId}", steamId);
        }
    }

    public int? GetTopScore(ulong steamId)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT TopScore FROM Scores WHERE SteamId = $steamId";
            command.Parameters.AddWithValue("$steamId", steamId.ToString());

            var result = command.ExecuteScalar();
            return result is long topScore ? (int)topScore : null;
        }
        catch (Exception ex)
        {
            Log.Error(ex, "EgrakiTracker: failed to read top score for SteamID {SteamId}", steamId);
            return null;
        }
    }

    public List<(string SteamId, string Username, int TopScore)> GetTopScores(int limit = 10)
    {
        var results = new List<(string, string, int)>();

        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT SteamId, Username, TopScore FROM Scores ORDER BY TopScore DESC LIMIT $limit";
            command.Parameters.AddWithValue("$limit", limit);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                results.Add((reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2)));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "EgrakiTracker: failed to read top scores");
        }

        return results;
    }

    public List<(string SteamId, string Username, int TopScore)> GetTopScores(int limit = 10, int offset = 0)
    {
        var results = new List<(string, string, int)>();

        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT SteamId, Username, TopScore FROM Scores
                ORDER BY TopScore DESC
                LIMIT $limit OFFSET $offset;
            """;
            command.Parameters.AddWithValue("$limit", limit);
            command.Parameters.AddWithValue("$offset", offset);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                results.Add((reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2)));
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "EgrakiTracker: failed to read top scores (limit={Limit}, offset={Offset})", limit, offset);
        }

        return results;
    }
}