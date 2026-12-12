using System;
using System.Collections.Generic;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchPause;

public class MatchPausePlugin : BasePlugin
{
    public override string ModuleName => "Match Pause (.p / .un)";
    public override string ModuleVersion => "1.0.0";
    public override string ModuleAuthor => "WorkBuddy";
    public override string ModuleDescription => "Chat commands to pause and unpause the CS2 match.";

    private bool _pauseRequested;
    private readonly Dictionary<int, DateTime> _lastUse = new Dictionary<int, DateTime>();
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2);

    public override void Load(bool hotReload)
    {
        RegisterListener<Listeners.OnPlayerChat>(OnPlayerChat);
        RegisterListener<Listeners.OnMapStart>(OnMapStart);
    }

    public override void Unload(bool hotReload)
    {
    }

    private void OnMapStart(string mapName)
    {
        _pauseRequested = false;
        _lastUse.Clear();
    }

    private void OnPlayerChat(CCSPlayerController player, string message, bool teamChat)
    {
        if (player == null || !player.IsValid || player.IsBot || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        string command = message.Trim();
        bool isPause = string.Equals(command, ".p", StringComparison.OrdinalIgnoreCase);
        bool isUnpause = string.Equals(command, ".un", StringComparison.OrdinalIgnoreCase);

        if (!isPause && !isUnpause)
        {
            return;
        }

        DateTime now = DateTime.UtcNow;
        if (_lastUse.TryGetValue(player.Slot, out DateTime last) && now - last < Cooldown)
        {
            player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}操作太频繁，请稍后再试。");
            return;
        }
        _lastUse[player.Slot] = now;

        if (isPause)
        {
            if (_pauseRequested)
            {
                player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}已请求过暂停，请等待下一次冻结时间生效。");
                return;
            }

            _pauseRequested = true;
            Server.ExecuteCommand("mp_pause_match");
            Server.PrintToChatAll($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}{player.PlayerName}暂停了比赛。");
            return;
        }

        _pauseRequested = false;
        Server.ExecuteCommand("mp_unpause_match");
        Server.PrintToChatAll($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}{player.PlayerName}结束暂停了比赛。");
    }
}
