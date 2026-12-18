using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.UserMessages;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchPause;

public class MatchPausePlugin : BasePlugin
{
    public override string ModuleName => "Match Pause (.p / .un + music)";
    public override string ModuleVersion => "1.1.9";
    public override string ModuleAuthor => "WorkBuddy";
    public override string ModuleDescription => "Chat commands to pause/unpause the match, with music while paused.";

    private sealed class PluginConfig
    {
        /// <summary>总开关。关掉后 .p/.un 仍然可用，只是不放歌。</summary>
        public bool EnableMusic { get; set; } = true;

        /// <summary>工坊音效包里的事件名（csgo_music + stop_music）。音频到位后才会响。</summary>
        public string PauseSoundEvent { get; set; } = "matchpause.music";
        public string StopSoundEvent { get; set; } = "matchpause.stop";

        /// <summary>优先用 EmitSound（客户端零操作）；事件解析不到时才走下面的客户端命令回退。</summary>
        public bool UseEmitSound { get; set; } = true;
        public string PauseSoundCommand { get; set; } = "";
        public string StopSoundCommand { get; set; } = "";

        /// <summary>曲长（秒），用于暂停超过一首歌时循环。等音频确定后改成实际秒数。</summary>
        public float MusicSeconds { get; set; } = 240f;
        public bool LoopWhilePaused { get; set; } = true;

        /// <summary>每多少 tick 检查一次 GamePaused（128tick 下 16 tick = 0.125 秒）。</summary>
        public int CheckEveryTicks { get; set; } = 16;

        /// <summary>和狙击插件共用的「立即闭嘴」命令（聊天 !noisy / .noisy / /noisy 都认）。</summary>
        public string StopCommand { get; set; } = "noisy";

        /// <summary>!noisy 静音后，若比赛还在暂停，多少秒后自动续播；SilenceWholePause=true 时忽略本项。</summary>
        public float ResumeAfterStopSeconds { get; set; } = 2.0f;

        /// <summary>
        /// 小写 !noisy / !pmstop 只停发送者本次暂停的音乐：一直静音到本次暂停结束（回合正式开始/换图）才清除，
        /// 期间循环重播也跳过该玩家；下一次暂停再正常播放。大写 !NOISY 才是跨回合/跨图永久停用。
        /// </summary>
        public bool SilenceWholePause { get; set; } = true;

        /// <summary>
        /// 精准停歌：SosStopSoundEvent usermessage，按 EmitSound 返回的 soundevent_guid 停掉对应实例。
        /// 之前只用 matchpause.stop（csgo_music + stop_music）实测停不掉，回合开始后音乐还在响。
        /// </summary>
        public bool UseSosStop { get; set; } = true;
        public int SosStopMessageId { get; set; } = 209;
        public string SosStopGuidField { get; set; } = "";
        /// <summary>SosStop 不可用/失败时的最后手段：给该玩家发 snd_restart。</summary>
        public bool AggressiveStopFallback { get; set; } = true;

        public bool DebugLog { get; set; } = true;
    }

    private PluginConfig _cfg = new PluginConfig();
    private bool _pauseRequested;
    private bool _musicOn;
    /// <summary>!NOISY（全大写）按玩家永久关闭，直到该玩家再输一次；不随换图重置。</summary>
    private readonly HashSet<int> _permDisabledSlots = new HashSet<int>();
    /// <summary>小写 !noisy / !pmstop：该玩家静音到这个时刻，到点只给他本人续播。</summary>
    private readonly Dictionary<int, DateTime> _mutedUntilUtc = new Dictionary<int, DateTime>();
    private readonly Dictionary<int, Timer> _resumeTimers = new Dictionary<int, Timer>();
    private int _tickCounter;
    private Timer _loopTimer;
    private DateTime _lastProbeErrorLog = DateTime.MinValue;
    private readonly Dictionary<int, DateTime> _lastUse = new Dictionary<int, DateTime>();
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2);

    // 每个玩家当前正在播的暂停音乐 soundevent_guid（精准停止用）
    private readonly Dictionary<int, uint> _playGuids = new Dictionary<int, uint>();
    private int _sosMessageId = 209;
    private string _sosGuidField = "";
    private Timer _sosProbeTimer;
    private int _sosProbeAttempts;
    private DateTime _sosNextScanUtc = DateTime.MinValue;

    public override void Load(bool hotReload)
    {
        LoadConfig();
        _sosMessageId = _cfg.SosStopMessageId;
        RegisterListener<Listeners.OnPlayerChat>(OnPlayerChat);
        RegisterListener<Listeners.OnMapStart>(OnMapStart);
        RegisterListener<Listeners.OnTick>(OnTick);
        Log("loaded v" + ModuleVersion + ", music=" + _cfg.EnableMusic
            + ", sosStop=" + _cfg.UseSosStop + "@" + _cfg.SosStopMessageId);
        ScheduleSosProbe(2.0f);
    }

    public override void Unload(bool hotReload)
    {
        foreach (var t in _resumeTimers.Values) { try { t?.Kill(); } catch { } }
        _resumeTimers.Clear();
        try { _sosProbeTimer?.Kill(); } catch { }
        _sosProbeTimer = null;
        try { StopMusic(); } catch { }
    }

    private void LoadConfig()
    {
        try
        {
            string path = Path.Combine(ModuleDirectory, "config.json");
            if (File.Exists(path))
            {
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                };
                var loaded = JsonSerializer.Deserialize<PluginConfig>(File.ReadAllText(path), options);
                if (loaded != null) _cfg = loaded;
            }
            else
            {
                File.WriteAllText(path, JsonSerializer.Serialize(_cfg, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception ex)
        {
            Log("config load failed: " + ex.GetType().Name + " " + ex.Message);
        }
    }

    private void OnMapStart(string mapName)
    {
        _pauseRequested = false;
        _lastUse.Clear();
        _musicOn = false;
        foreach (var t in _resumeTimers.Values) { try { t?.Kill(); } catch { } }
        _resumeTimers.Clear();
        _mutedUntilUtc.Clear();
        // 注意：_permDisabledSlots 是「永久禁用」，故意不随换图重置，直到该玩家再次输入大写 !NOISY 恢复。
        _tickCounter = 0;
        _playGuids.Clear();
        KillLoopTimer();
    }

    /// <summary>该玩家是否被自己屏蔽（大写永久 或 小写临时静音期内）。</summary>
    private bool IsSuppressed(int slot)
    {
        if (_permDisabledSlots.Contains(slot)) return true;
        return _mutedUntilUtc.TryGetValue(slot, out var until) && DateTime.UtcNow < until;
    }

    // ---------------------------------------------------------------- SosStop（按 guid 精准停歌）

    private void ScheduleSosProbe(float delay)
    {
        if (!_cfg.UseSosStop) return;
        try { _sosProbeTimer?.Kill(); } catch { }
        _sosProbeTimer = AddTimer(Math.Max(0.2f, delay), () =>
        {
            _sosProbeTimer = null;
            if (_sosGuidField.Length > 0) return;
            if (ResolveSosMessage())
            {
                Log("sos ready: id=" + _sosMessageId + " field='" + _sosGuidField + "'");
                return;
            }
            if (++_sosProbeAttempts < 10) ScheduleSosProbe(2.0f);
            else Log("sos UNAVAILABLE after " + _sosProbeAttempts + " attempts -> 停歌只能走兜底");
        }, TimerFlags.STOP_ON_MAPCHANGE);
    }

    private bool ResolveSosMessage()
    {
        if (!_cfg.UseSosStop) return false;
        if (_sosGuidField.Length > 0) return true;
        if (DateTime.UtcNow < _sosNextScanUtc) return false;

        var ids = new List<int>();
        if (_cfg.SosStopMessageId > 0) ids.Add(_cfg.SosStopMessageId);
        int cached = ReadSosIdCache();
        if (cached > 0 && !ids.Contains(cached)) ids.Add(cached);

        foreach (int id in ids)
        {
            UserMessage um = null;
            try { um = UserMessage.FromId(id); }
            catch (Exception ex) { Log("sos probe FromId(" + id + ") -> " + ex.GetType().Name + " " + ex.Message); }
            if (um != null && TryUseSosMessage(um, "FromId(" + id + ")")) return true;
        }

        foreach (string nm in new[] { "SosStopSoundEvent", "StopSoundEvent" })
        {
            UserMessage um = null;
            try { um = UserMessage.FromPartialName(nm); }
            catch (Exception ex) { Log("sos probe FromPartialName('" + nm + "') -> " + ex.GetType().Name + " " + ex.Message); }
            if (um != null && TryUseSosMessage(um, "FromPartialName('" + nm + "')")) return true;
        }

        if (ScanForSosMessage()) return true;

        _sosNextScanUtc = DateTime.UtcNow.AddSeconds(30);
        Log("sos UNAVAILABLE -> 播放可以，停歌只能走兜底");
        return false;
    }

    private bool ScanForSosMessage()
    {
        Log("sos scan: 扫描 usermessage 1..420（版本更新后 id 会变，成功一次就缓存）");
        var hits = new List<string>();
        bool ok = false;
        for (int id = 1; id <= 420 && !ok; id++)
        {
            UserMessage um = null;
            try { um = UserMessage.FromId(id); }
            catch { continue; }
            if (um == null) continue;

            string name = SafeName(um);
            if (name.IndexOf("StopSound", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                hits.Add(id + "=" + name);
                ok = TryUseSosMessage(um, "scan id=" + id);
            }
            else
            {
                try { um.Dispose(); } catch { }
            }
        }
        Log("sos scan done: found=[" + string.Join(", ", hits) + "] -> id=" + _sosMessageId + " field='" + _sosGuidField + "'");
        return ok;
    }

    private bool TryUseSosMessage(UserMessage um, string how)
    {
        int id = SafeId(um);
        string name = SafeName(um);
        string info = "sos probe " + how + " -> id=" + id + " name='" + name + "'";

        if (name.IndexOf("StopSound", StringComparison.OrdinalIgnoreCase) < 0)
        {
            Log(info + " (skip: 不是 StopSound 消息)");
            try { um.Dispose(); } catch { }
            return false;
        }

        foreach (string f in SosFieldCandidates())
        {
            string w;
            try { um.SetUInt(f, 0u); w = "ok"; }
            catch (Exception ex) { w = ex.GetType().Name; }
            info += " [" + f + ":" + w + "]";

            if (w == "ok" && _sosGuidField.Length == 0)
            {
                _sosMessageId = id;
                _sosGuidField = f;
                WriteSosIdCache(id);
            }
        }

        try
        {
            string dbg = um.DebugString ?? "";
            if (dbg.Length > 0) info += " debug='" + dbg + "'";
        }
        catch { }
        Log(info);
        try { um.Dispose(); } catch { }
        return _sosGuidField.Length > 0;
    }

    private string[] SosFieldCandidates()
    {
        if (!string.IsNullOrWhiteSpace(_cfg.SosStopGuidField)) return new[] { _cfg.SosStopGuidField };
        return new[] { "soundevent_guid", "sound_event_guid", "soundevent_id", "guid" };
    }

    private string SosCachePath => Path.Combine(ModuleDirectory, "sos-message.id");

    private int ReadSosIdCache()
    {
        try
        {
            if (!File.Exists(SosCachePath)) return 0;
            string txt = File.ReadAllText(SosCachePath).Trim();
            return int.TryParse(txt, out int v) ? v : 0;
        }
        catch { return 0; }
    }

    private void WriteSosIdCache(int id)
    {
        try { File.WriteAllText(SosCachePath, id.ToString()); } catch { }
    }

    private static int SafeId(UserMessage um)
    {
        try { return um.Id; } catch { return -1; }
    }

    private static string SafeName(UserMessage um)
    {
        try { return um.Name ?? ""; } catch { return ""; }
    }

    private bool SendSosStop(CCSPlayerController player, uint guid)
    {
        if (_sosGuidField.Length == 0)
        {
            if (!ResolveSosMessage())
            {
                Log("sos stop skipped (no usable message/field) slot=" + player.Slot);
                return false;
            }
        }

        UserMessage um = null;
        try
        {
            um = UserMessage.FromId(_sosMessageId);
            if (um == null)
            {
                Log("sos stop: FromId(" + _sosMessageId + ") returned null");
                return false;
            }
            um.SetUInt(_sosGuidField, guid);
            um.Recipients = new RecipientFilter(new[] { player.Slot });
            um.Send();
            Log("sos stop guid=" + guid + " field='" + _sosGuidField + "' slot=" + player.Slot + " -> sent");
            return true;
        }
        catch (Exception ex)
        {
            Log("sos stop failed: " + ex.GetType().Name + " " + ex.Message);
            return false;
        }
        finally
        {
            try { um?.Dispose(); } catch { }
        }
    }

    /// <summary>
    /// 暂停音乐只认「回合开始的冻结时间 + 真正暂停」：
    /// mp_pause_match 在本回合中途只是排队到下一次冻结时间生效（MatchWaitingForResume 会提前置位），
    /// 提前放歌会在一整回合里一直响，所以必须等 FreezePeriod 也为 true 才开始。
    /// 解除暂停后冻结倒计时走完、回合正式开打（FreezePeriod=false）才停歌。
    /// </summary>
    private void OnTick()
    {
        if (!_cfg.EnableMusic) return;
        if (++_tickCounter < Math.Max(1, _cfg.CheckEveryTicks)) return;
        _tickCounter = 0;

        bool paused = IsGamePaused();
        bool freeze = IsFreezePeriod();

        if (_musicOn)
        {
            // 暂停在冻结时间内解除时，FreezePeriod 仍为 true（冻结倒计时继续走）；
            // 一直放到回合计时正式开始（FreezePeriod 变 false）再停。
            if (!freeze)
            {
                _musicOn = false;
                StopMusic();
                ClearTransientState();
            }
            return;
        }

        if (paused && freeze)
        {
            _pauseRequested = false;
            _musicOn = true;
            StartMusic();
            return;
        }

        if (!paused)
        {
            ClearTransientState();
        }
    }

    private void ClearTransientState()
    {
        foreach (var t in _resumeTimers.Values) { try { t?.Kill(); } catch { } }
        _resumeTimers.Clear();
        _mutedUntilUtc.Clear();
    }

    private bool IsGamePaused()
    {
        try
        {
            var rules = Utilities.GetGameRules();
            if (rules == null) return false;
            // mp_pause_match 停在 freeze time 时置的是 MatchWaitingForResume（SourceMod 的 IsPaused 也查它）；
            // GamePaused 是引擎底层暂停开关，实测单独查它一直是 false，导致 .p 永远不放歌。
            return rules.MatchWaitingForResume || rules.GamePaused;
        }
        catch (Exception ex)
        {
            if ((DateTime.UtcNow - _lastProbeErrorLog).TotalSeconds > 10)
            {
                _lastProbeErrorLog = DateTime.UtcNow;
                Log("GamePaused probe failed: " + ex.GetType().Name + " " + ex.Message);
            }
            return false;
        }
    }

    private bool IsFreezePeriod()
    {
        try
        {
            var rules = Utilities.GetGameRules();
            return rules != null && rules.FreezePeriod;
        }
        catch { return false; }
    }

    private void StartMusic()
    {
        KillLoopTimer();
        if (!_cfg.EnableMusic) return;

        int count = 0;
        foreach (var player in Utilities.GetPlayers())
        {
            if (!IsHuman(player)) continue;
            if (IsSuppressed(player.Slot)) continue;
            if (EmitPauseMusicFor(player, "pause")) count++;
        }
        Log("pause music started (freeze time, match paused) players=" + count);

        if (_cfg.LoopWhilePaused && _cfg.MusicSeconds > 0)
        {
            _loopTimer = AddTimer(_cfg.MusicSeconds, () =>
            {
                _loopTimer = null;
                if (_musicOn) StartMusic();
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }
    }

    /// <summary>给单个玩家发暂停音乐并记录 guid；循环重播前先停掉他上一条，避免新旧叠音。</summary>
    private bool EmitPauseMusicFor(CCSPlayerController player, string label)
    {
        if (player == null || !player.IsValid) return false;
        if (_playGuids.TryGetValue(player.Slot, out uint oldGuid) && oldGuid != 0)
        {
            if (_cfg.UseSosStop && SendSosStop(player, oldGuid))
                Log("previous music stopped via sos guid=" + oldGuid + " slot=" + player.Slot + " before " + label);
            _playGuids.Remove(player.Slot);
        }

        uint guid = PlayOne(player, _cfg.PauseSoundEvent, _cfg.PauseSoundCommand, label);
        if (guid != 0)
        {
            _playGuids[player.Slot] = guid;
            return true;
        }
        return false;
    }

    private void StopMusic()
    {
        KillLoopTimer();
        if (!_cfg.EnableMusic) return;

        foreach (var player in Utilities.GetPlayers())
        {
            if (!IsHuman(player)) continue;
            StopMusicForPlayer(player, "round-live", true);
        }
        _playGuids.Clear();
        Log("pause music stopped (round went live)");
    }

    /// <summary>
    /// 停某个玩家的暂停音乐：优先 SosStopSoundEvent 按 guid 精准停掉；
    /// 没有 guid 或 SosStop 失败时才退回 matchpause.stop 事件 + 可选 snd_restart。
    /// </summary>
    private bool StopMusicForPlayer(CCSPlayerController player, string reason, bool fallback)
    {
        if (player == null || !player.IsValid) return false;
        int slot = player.Slot;
        bool hadGuid = _playGuids.TryGetValue(slot, out uint guid) && guid != 0;
        _playGuids.Remove(slot);

        if (hadGuid && _cfg.UseSosStop && SendSosStop(player, guid))
            return true;

        if (!fallback)
        {
            Log("stop " + reason + " skipped slot=" + slot + " (no guid)");
            return false;
        }

        // 兜底一：老的 matchpause.stop 事件（实测停不干净，只在 SosStop 不可用时兜底）
        PlayOne(player, _cfg.StopSoundEvent, _cfg.StopSoundCommand, "stop-" + reason);

        // 兜底二：如果原本有 guid 却停失败，可选发 snd_restart 强制清掉该客户端音效
        if (hadGuid && _cfg.AggressiveStopFallback)
        {
            try
            {
                player.ExecuteClientCommand("snd_restart");
                Log("stop " + reason + ": snd_restart sent slot=" + slot);
            }
            catch (Exception ex)
            {
                Log("stop " + reason + ": snd_restart failed " + ex.GetType().Name + " " + ex.Message);
            }
        }
        return false;
    }

    /// <summary>
    /// !noisy / !pmstop 共用的手动静音：只停发送者自己的歌，其他人照常听。
    /// 默认静音到本次暂停结束（ClearTransientState 清除），期间循环重播跳过该玩家；下一次暂停重新正常播放。
    /// 大写 !NOISY 永久禁用不续播。
    /// </summary>
    private void ManualStop(CCSPlayerController issuer, string label)
    {
        int slot = issuer.Slot;
        if (_permDisabledSlots.Contains(slot))
        {
            issuer.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}暂停音乐已为你永久关闭，输入 {ChatColors.RED}!NOISY{ChatColors.WHITE} 恢复。");
            return;
        }
        if (!_musicOn && !IsGamePaused())
        {
            issuer.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}当前没有暂停音乐；暂停时输入 {ChatColors.RED}!noisy{ChatColors.WHITE} 可停止本次暂停音乐。");
            return;
        }

        if (_resumeTimers.TryGetValue(slot, out var old)) { try { old?.Kill(); } catch { } }
        _resumeTimers.Remove(slot);

        // 只停发送者本人的音乐，不动其他玩家；循环重播时 IsSuppressed 也会跳过该玩家。
        StopMusicForPlayer(issuer, label, _musicOn);

        float delay = Math.Max(0f, _cfg.ResumeAfterStopSeconds);
        if (_cfg.SilenceWholePause || delay <= 0f)
        {
            // DateTime.MaxValue = 本次暂停结束前一直静音；回合正式开始/换图时 ClearTransientState 清除。
            _mutedUntilUtc[slot] = DateTime.MaxValue;
            issuer.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}已为你静音，本次暂停不再播放（只影响你自己，下次暂停恢复）。");
            Log("manual stop (" + label + ") by slot " + slot + ", muted for whole pause (others unaffected)");
            return;
        }

        _mutedUntilUtc[slot] = DateTime.UtcNow.AddSeconds(delay);
        _resumeTimers[slot] = AddTimer(Math.Max(0.05f, delay), () =>
        {
            _resumeTimers.Remove(slot);
            _mutedUntilUtc.Remove(slot);
            // 到点后只在「仍在暂停 + 仍播放中 + 没被自己永久禁用」时给这个人续播。
            if (!_musicOn || _permDisabledSlots.Contains(slot) || !IsGamePaused()) return;
            var target = Utilities.GetPlayerFromSlot(slot);
            if (!IsHuman(target)) return;
            EmitPauseMusicFor(target, "resume-self");
            Log("resume music for slot " + slot);
        }, TimerFlags.STOP_ON_MAPCHANGE);

        issuer.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}已为你静音，{delay:0.0} 秒后自动恢复（只影响你自己）。");
        Log("manual stop (" + label + ") by slot " + slot + ", resume in " + delay + "s (others unaffected)");
    }

    /// <summary>
    /// 停止用的是工坊包里的 matchpause.stop：同样是 csgo_music + stop_music=true，
    /// 正常停歌已改用 SosStopSoundEvent 按 guid 精准停；这里只做事件回退，返回 EmitSound 的 guid。
    /// </summary>
    private uint PlayOne(CCSPlayerController player, string eventName, string fallbackCmd, string label)
    {
        if (_cfg.UseEmitSound && !string.IsNullOrWhiteSpace(eventName))
        {
            try
            {
                uint guid = player.EmitSound(eventName, new RecipientFilter(new[] { player.Slot }), 1.0f, 1.0f);
                Log("emit " + label + " '" + eventName + "' slot=" + player.Slot + " guid=" + guid);
                if (guid != 0) return guid;
            }
            catch (Exception ex)
            {
                Log("emit " + label + " failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackCmd))
        {
            try
            {
                player.ExecuteClientCommand(fallbackCmd);
                Log("fallback " + label + " '" + fallbackCmd + "' slot=" + player.Slot);
            }
            catch (Exception ex)
            {
                Log("fallback " + label + " failed: " + ex.GetType().Name + " " + ex.Message);
            }
        }
        return 0;
    }

    private void KillLoopTimer()
    {
        try { _loopTimer?.Kill(); } catch { }
        _loopTimer = null;
    }

    private static bool IsHuman(CCSPlayerController player)
    {
        return player != null && player.IsValid && !player.IsBot;
    }

    /// <summary>命令主体是否全为大写字母（!NOISY 才算，!Noisy / !noisy 都不算）。</summary>
    private static bool IsAllUpper(string s)
    {
        bool hasLetter = false;
        foreach (char c in s)
        {
            if (!char.IsLetter(c)) continue;
            hasLetter = true;
            if (char.IsLower(c)) return false;
        }
        return hasLetter;
    }

    private void OnPlayerChat(CCSPlayerController player, string message, bool teamChat)
    {
        if (!IsHuman(player) || string.IsNullOrWhiteSpace(message)) return;

        string command = message.Trim();
        bool isPause = string.Equals(command, ".p", StringComparison.OrdinalIgnoreCase);
        bool isUnpause = string.Equals(command, ".un", StringComparison.OrdinalIgnoreCase);
        bool isTest = string.Equals(command, "!pmtest", StringComparison.OrdinalIgnoreCase);
        bool isTestStop = string.Equals(command, "!pmstop", StringComparison.OrdinalIgnoreCase);

        // 和狙击插件的 !noisy 对齐：! / . / / 三种前缀都认。
        // 命令主体全大写（!NOISY）= 永久禁用/恢复开关；其它大小写 = 往常短暂静音。
        string bare = command.Length > 1 && (command[0] == '!' || command[0] == '.' || command[0] == '/')
            ? command.Substring(1)
            : command;
        bool isNoisy = !string.IsNullOrWhiteSpace(_cfg.StopCommand)
            && string.Equals(bare, _cfg.StopCommand, StringComparison.OrdinalIgnoreCase);

        if (isNoisy)
        {
            // 只影响发送者自己；全大写为该玩家永久开关，其它大小写为本次静音。
            int slot = player.Slot;
            if (IsAllUpper(bare))
            {
                bool nowDisabled = !_permDisabledSlots.Contains(slot);
                if (nowDisabled)
                {
                    _permDisabledSlots.Add(slot);
                    _mutedUntilUtc.Remove(slot);
                    if (_resumeTimers.TryGetValue(slot, out var old)) { try { old?.Kill(); } catch { } }
                    _resumeTimers.Remove(slot);
                    StopMusicForPlayer(player, "permanent-stop", true);
                    player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}已为你永久关闭暂停音乐（只影响你自己），再输一次 {ChatColors.RED}!NOISY{ChatColors.WHITE} 恢复。");
                }
                else
                {
                    _permDisabledSlots.Remove(slot);
                    _mutedUntilUtc.Remove(slot);
                    if (_resumeTimers.TryGetValue(slot, out var oldResume)) { try { oldResume?.Kill(); } catch { } }
                    _resumeTimers.Remove(slot);
                    player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}已为你恢复暂停音乐。");
                    // 若此刻正在暂停，给这个人补上音乐（其他人不受影响）。
                    if (_musicOn && IsGamePaused()) EmitPauseMusicFor(player, "resume-self");
                }
                Log("permanent disable=" + nowDisabled + " for slot " + slot + " (others unaffected)");
            }
            else
            {
                ManualStop(player, "noisy-stop");
            }
            return;
        }

        if (isTestStop)
        {
            ManualStop(player, "manual-stop");
            return;
        }

        if (!isPause && !isUnpause && !isTest) return;

        DateTime now = DateTime.UtcNow;
        if (_lastUse.TryGetValue(player.Slot, out DateTime last) && now - last < Cooldown)
        {
            player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}操作太频繁，请稍后再试。");
            return;
        }
        _lastUse[player.Slot] = now;

        if (isTest)
        {
            if (!_cfg.EnableMusic)
            {
                player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}音乐开关已关闭。");
                return;
            }
            if (EmitPauseMusicFor(player, "manual-pause"))
                player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}测试音乐已发送（如有延迟请看服务器日志）。");
            else
                player.PrintToChat($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}测试音乐发送失败，请看服务器日志。");
            return;
        }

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
            Log("pause requested by slot " + player.Slot + ", waiting for engine GamePaused");
            return;
        }

        _pauseRequested = false;
        Server.ExecuteCommand("mp_unpause_match");
        // 不在 .un 里立刻停歌：解除暂停后还要走完当前冻结时间，回合正式开始（FreezePeriod=false）时由 OnTick 停。
        Server.PrintToChatAll($" {ChatColors.GREEN}[暂停] {ChatColors.WHITE}{player.PlayerName}结束暂停了比赛。");
        Log("unpause requested by slot " + player.Slot + " (music keeps playing until round goes live)");
    }

    private void Log(string message)
    {
        if (!_cfg.DebugLog) return;
        string line = DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + " | " + message;
        try { Console.WriteLine("[MatchPause] " + message); } catch { }
        // Console.WriteLine 随 -condebug 不一定落到可查日志，额外写插件目录文件便于实测核对。
        try { File.AppendAllText(Path.Combine(ModuleDirectory, "MatchPause.log"), line + "\n"); } catch { }
    }
}
