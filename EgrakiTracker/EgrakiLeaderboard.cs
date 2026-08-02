using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;

namespace EgrakiTracker;

public class LeaderboardColumn
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
}

public class LeaderboardRow
{
    public string SteamId { get; set; } = "";
    public string Username { get; set; } = "";
    public int TopScore { get; set; }
}

public class LeaderboardResponse
{
    public List<LeaderboardColumn> Columns { get; set; } = new();
    public List<LeaderboardRow> Rows { get; set; } = new();
}


[ApiController]
[Route("api/table")]
public class EgrakiLeaderboardController : ControllerBase
{
    private const int PageSize = 10;

    private readonly EgrakiScoreRepository _scoreRepository;

    public EgrakiLeaderboardController(EgrakiScoreRepository scoreRepository)
    {
        _scoreRepository = scoreRepository;
    }

    [HttpGet]
    public ActionResult<LeaderboardResponse> Get([FromQuery] int page = 1)
    {
        page = Math.Max(1, page);
        int offset = (page - 1) * PageSize;

        var entries = _scoreRepository.GetTopScores(PageSize, offset);

        var rows = new List<LeaderboardRow>(entries.Count);
        foreach (var (steamId, username, topScore) in entries)
        {
            rows.Add(new LeaderboardRow
            {
                SteamId = steamId,
                Username = username,
                TopScore = topScore
            });
        }

        var response = new LeaderboardResponse
        {
            Columns = new List<LeaderboardColumn>
            {
                new() { Key = "steamId", Label = "SteamId" },
                new() { Key = "username", Label = "Username" },
                new() { Key = "topScore", Label = "TopScore" }
            },
            Rows = rows
        };

        return Ok(response);
    }
}