using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Extensions;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.UserMessages;
using CounterStrikeSharp.API.Modules.Utils;
using Timer = CounterStrikeSharp.API.Modules.Timers.Timer;

namespace SniperSpotlight;

/// <summary>
/// AWP / SSG08（鸟狙）击杀触发：保留原本击杀卡牌，把自定义图片叠在卡牌上方，
/// 音乐只发给触发者本人；空枪切换到另一套图片/音乐；回合结束保留一段庆祝时间后清除。
/// 图片：Workshop Panorama Custom HUD；通过游戏连接更新可见状态，不依赖额外端口或 HTML 刷新。
/// 音乐：优先用引擎 EmitSound（能拿到 soundevent_guid，可用 SosStopSoundEvent 精准停掉），
///       拿不到 guid 时自动回退到客户端 play 命令。
/// </summary>
public class SniperSpotlightPlugin : BasePlugin
{
    public override string ModuleName => "Sniper Spotlight";
    public override string ModuleVersion => "1.5.0";
    public override string ModuleAuthor => "WorkBuddy";
    public override string ModuleDescription => "AWP/SSG08 kill spotlight with stoppable per-player music.";

    private enum SpotlightMode { None, Success, Miss }

    private sealed class PluginConfig
    {
        // ---- 图片 ----
        // Custom HUD 图片来自 Workshop addon，状态只在显示/清除时通过游戏连接发送。
        public bool UseCustomHud { get; set; } = true;
        public string CustomHudLayout { get; set; } = "panorama/layout/custom_game/sniperspotlight.vxml_c";
        public int CustomHudImageWidth { get; set; } = 300;
        public int CustomHudImageHeight { get; set; } = 313;
        public string RoundEndStopSoundEvent { get; set; } = "matchpause.stop";
        public string SuccessImage { get; set; } = "nb.png";
        public string MissImage { get; set; } = "sb.png";
        public string ImageHtmlTemplate { get; set; } = "<img src='{url}' width='{width}'{height}>";
        public int ImageWidth { get; set; } = 200;
        public int ImageHeight { get; set; } = 0;
        // 已废弃：图片改为每 tick 持续刷新，见 OnTick。保留字段只为兼容旧 config。
        public float ImageRefreshSeconds { get; set; } = 20.0f;
        // >0：固定显示这么多秒；<=0：一直显示到回合边界 + CelebrationGraceSeconds。
        public float ImageDurationSeconds { get; set; } = 0.0f;
        public int ImageRefreshTicks { get; set; } = 8;
        public bool ShowCenterImage { get; set; } = true;
        public int ImageHttpPort { get; set; } = 8765;
        public string ImageHttpHost { get; set; } = "";

        // 内网穿透时客户端连不到服务器的 http://内网IP:8765，图片就空白。
        // 打开这个开关后，图片改成 base64 data URI 直接塞进 HTML，随游戏数据走现有隧道，
        // 不依赖任何 HTTP 端口；代价是每次刷新要多发约 10KB 文本。
        // 图片请用已经压小的小图（如 nb_small.jpg / sb_small.jpg，约 7KB）。
        public bool UseEmbeddedImage { get; set; } = true;
        public string SuccessImageEmbedded { get; set; } = "nb_small.jpg";
        public string MissImageEmbedded { get; set; } = "sb_small.jpg";

        // 回合结束/开始后，图片再多留这么多秒。
        // 关键：很多时候你狙死的就是本回合最后一个人，回合会在几毫秒内结束，
        // 不留缓冲的话刚出现的图会被立刻清掉（表现就是"正赛狙到永远看不到图"）。
        public float CelebrationGraceSeconds { get; set; } = 8.0f;

        // ---- 音乐 ----
        // 优先发声道：引擎 soundevent（能拿 guid，可精准停止）。
        public string SuccessSoundEvent { get; set; } = "sniperspotlight.nb";
        public string MissSoundEvent { get; set; } = "sniperspotlight.sb";
        // 回退声道：EmitSound 拿不到 guid（事件名解析失败）时，用客户端 play 直接播文件。
        public string SuccessSoundCommand { get; set; } = "play sounds/sniperspotlight/nb.vsnd";
        public string MissSoundCommand { get; set; } = "play sounds/sniperspotlight/sb.vsnd";
        public bool UseEmitSound { get; set; } = true;
        public bool FallbackToClientPlay { get; set; } = true;

        // 停止：SosStopSoundEvent 这个 usermessage 用 guid 停掉指定的一条音效实例。
        public bool UseSosStop { get; set; } = true;
        public int SosStopMessageId { get; set; } = 209;
        // 留空则自动在 soundevent_guid / guid / soundevent_id 里探测。
        public string SosStopGuidField { get; set; } = "";
        // 手动 !noisy 时额外尝试的客户端命令（SosStop 不可用时兜底）。
        public string StopSoundCommand { get; set; } = "stop";
        // !noisy 在 guid 停止失败时，是否再补一条 snd_restart（会短暂重启客户端音效系统）。
        public bool AggressiveStopFallback { get; set; } = false;

        // 曲长（秒）。歌播完就当作"这一次结束了"：清掉 guid，之后还可以再触发。
        // nb.mp3 = 3:30 = 210s，sb.mp3 = 4:45 = 285s。
        public float SuccessMusicSeconds { get; set; } = 210.0f;
        public float MissMusicSeconds { get; set; } = 285.0f;
        // true：一首播完后再狙到/空枪会重新从头播（默认）；
        // false：一首播完就保持安静，直到回合重置。
        public bool ReplayAfterMusicEnds { get; set; } = true;
        // 已废弃：早期用来做循环，用户明确要求"播放完毕不用再循环"，保留只为兼容旧配置。
        public float SuccessMusicRepeatSeconds { get; set; } = 205.0f;
        public float MissMusicRepeatSeconds { get; set; } = 280.0f;
        // 图片到期时是否连音乐一起停（默认只停图，歌继续放，用 !noisy 手动停）。
        public bool StopMusicWhenImageExpires { get; set; } = false;
        // 回合结束时是否立刻停音乐（默认不停：最后一击的歌不该被回合结束掐掉）。
        public bool StopMusicOnRoundEnd { get; set; } = false;

        public bool IncludeTeammates { get; set; } = false;
        // true：图片+音乐发给全场真人玩家（5v5 十人都能看到/听到）。
        // 图片是内嵌 data URI，跟着游戏数据走现有 UDP 隧道；音乐走工坊包，两者都不额外开端口。
        public bool ShowToAllPlayers { get; set; } = true;
        public bool OnlyHeadshot { get; set; } = false;
        public float MissDetectDelaySeconds { get; set; } = 0.45f;
        public float MusicStartDelaySeconds { get; set; } = 0.15f;
        // 播放方式不支持停止（走 play 回退）时，一个回合只让第一首响，避免两首叠着。
        public bool MusicOncePerRoundWhenUnstoppable { get; set; } = true;

        public string NoisyCommand { get; set; } = "noisy";
        public float MissIgnoreAfterRoundStartSeconds { get; set; } = 3.0f;
        public float PreviewSeconds { get; set; } = 5.0f;
        public bool DebugLog { get; set; } = true;
    }

    private sealed class PendingShot
    {
        public Timer CheckTimer;
    }

    private PluginConfig _cfg = new PluginConfig();
    private readonly Dictionary<string, string> _imageUrls = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private HttpImageServer _httpServer;
    private CCSCustomHudLayout _customHud;
    private bool _customHudCreationFailed;
    private readonly HashSet<int> _hudVisibleSlots = new HashSet<int>();
    private bool _legacyHtmlVisible;
    private bool _roundEndAudioLock;

    private SpotlightMode _mode = SpotlightMode.None;
    private int _ownerSlot = -1;
    /// <summary>>=0 时为预览模式：图片/音乐只发给这一个玩家（!snipnb / !snipsb）。</summary>
    private int _previewSlot = -1;
    /// <summary>!NOISY（全大写）按玩家切换：永久关闭/恢复该玩家自己的狙击音乐，不随换图重置。</summary>
    private readonly HashSet<int> _permDisabledSlots = new HashSet<int>();
    /// <summary>!noisy（小写）：本次展示内静音该玩家自己，下一次新的狙击事件自动恢复。</summary>
    private readonly HashSet<int> _mutedSlots = new HashSet<int>();

    /// <summary>该玩家当前是否被自己屏蔽（大写永久 或 小写本次）。</summary>
    private bool IsSuppressed(int slot)
    {
        return _permDisabledSlots.Contains(slot) || _mutedSlots.Contains(slot);
    }
    private Timer _imageTimer;
    private Timer _musicPlayTimer;
    /// <summary>每个玩家各自的曲长计时器：一个玩家 !noisy 不会影响其他人的曲末状态。</summary>
    private readonly Dictionary<int, Timer> _musicEndTimers = new Dictionary<int, Timer>();
    private DateTime _imageUntil = DateTime.MinValue;
    private DateTime _roundStartUtc = DateTime.MinValue;
    private int _tickCounter;
    private readonly Dictionary<int, PendingShot> _pendingShots = new Dictionary<int, PendingShot>();
    private readonly Dictionary<int, DateTime> _hits = new Dictionary<int, DateTime>();

    // 每个玩家当前正在播的 soundevent_guid（0 / 不存在 = 没有可控实例）
    private readonly Dictionary<int, uint> _playGuids = new Dictionary<int, uint>();
    // 最近一次起播是否拿到了 guid（拿到 = 可以精准停止 = 允许中途换曲）
    private bool _guidPlayback;
    private SpotlightMode _musicPlayedThisRound = SpotlightMode.None;

    private string _assetVersion = "1";
    private int _sosMessageId;
    private string _sosGuidField = "";
    // 探测调度：CS2 每次大版本更新都会重排 usermessage id（1.42 起 209 不再是
    // SosStopSoundEvent），而且插件 Load 阶段消息表还没注册完，所以不能在 Load 里探。
    private Timer _sosProbeTimer;
    private int _sosProbeAttempts;
    private DateTime _sosNextScanUtc = DateTime.MinValue;
    private static string _logPath = "";
    private static readonly object _logSync = new object();

    public override void Load(bool hotReload)
    {
        _logPath = Path.Combine(ModuleDirectory, "SniperSpotlight.log");
        _assetVersion = DateTime.UtcNow.Ticks.ToString();

        LoadConfig();
        _sosMessageId = _cfg.SosStopMessageId;
        Log("==== SniperSpotlight " + ModuleVersion + " loading (hotReload=" + hotReload + ") dir=" + ModuleDirectory);
        if (!_cfg.UseCustomHud) StartImageServer();
        LoadImageResources();

        RegisterListener<Listeners.OnMapStart>(OnMapStart);
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnPlayerChat>(OnPlayerChat);

        // !noisy 只通过 OnPlayerChat 处理（需要读原始大小写来区分 !NOISY 永久禁用）；
        // 不再 AddCommand，否则 !noisy 会同时触发命令和聊天监听，导致大写切换被翻转两次。
        AddCommand("snipnb", "只给自己预览狙击命中图片和音效", OnPreviewNbCommand);
        AddCommand("snipsb", "只给自己预览狙击空枪图片和音效", OnPreviewSbCommand);

        RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath, HookMode.Pre);
        RegisterEventHandler<EventWeaponFire>(OnWeaponFire, HookMode.Post);
        RegisterEventHandler<EventBulletDamage>(OnBulletDamage, HookMode.Post);
        RegisterEventHandler<EventRoundEnd>(OnRoundEnd, HookMode.Post);
        RegisterEventHandler<EventRoundStart>(OnRoundStart, HookMode.Post);

        // 运行目录由 win.bat 生成，启动时让游戏先完成实体系统初始化，再创建全局 HUD entity。
        AddTimer(1.0f, EnsureCustomHud, TimerFlags.STOP_ON_MAPCHANGE);

        Log("loaded. emitEvents='" + _cfg.SuccessSoundEvent + "|" + _cfg.MissSoundEvent
            + "' playFallback='" + _cfg.SuccessSoundCommand + "|" + _cfg.MissSoundCommand
            + "' useEmit=" + _cfg.UseEmitSound + " fallback=" + _cfg.FallbackToClientPlay
            + " sosStop=" + _cfg.UseSosStop + "@" + _cfg.SosStopMessageId
            + " grace=" + _cfg.CelebrationGraceSeconds + "s");

        // 延迟探测：Load 阶段 usermessage 表可能还没注册，立刻探测必然失败。
        ScheduleSosProbe(2.0f);
    }

    /// <summary>
    /// 延迟探测 SosStopSoundEvent：先试配置/缓存里的 id，再试部分名，最后全表扫描。
    /// 结果写进 _sosMessageId / _sosGuidField，并落盘缓存，下次启动不用再扫。
    /// </summary>
    private void ScheduleSosProbe(float delay)
    {
        if (!_cfg.UseSosStop) return;
        _sosProbeTimer?.Kill();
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
            else Log("sos UNAVAILABLE after " + _sosProbeAttempts + " attempts -> 只能播放，停不了");
        });
    }

    private bool ResolveSosMessage()
    {
        if (!_cfg.UseSosStop) return false;
        if (_sosGuidField.Length > 0) return true;
        if (DateTime.UtcNow < _sosNextScanUtc) return false;

        // 1) 配置里的 id + 上次扫出来的缓存 id
        var ids = new List<int>();
        if (_cfg.SosStopMessageId > 0) ids.Add(_cfg.SosStopMessageId);
        int cached = ReadSosIdCache();
        if (cached > 0 && !ids.Contains(cached)) ids.Add(cached);

        foreach (int id in ids)
        {
            UserMessage um = null;
            try { um = UserMessage.FromId(id); }
            catch (Exception ex)
            {
                Log("sos probe FromId(" + id + ") -> " + ex.GetType().Name + " " + ex.Message);
            }
            if (um != null && TryUseSosMessage(um, "FromId(" + id + ")")) return true;
        }

        // 2) 部分名匹配（不同版本可能带 CMsg 前缀）
        foreach (string nm in new[] { "SosStopSoundEvent", "StopSoundEvent" })
        {
            UserMessage um = null;
            try { um = UserMessage.FromPartialName(nm); }
            catch (Exception ex)
            {
                Log("sos probe FromPartialName('" + nm + "') -> " + ex.GetType().Name + " " + ex.Message);
            }
            if (um != null && TryUseSosMessage(um, "FromPartialName('" + nm + "')")) return true;
        }

        // 3) 全表扫描：id 变了就靠这一步找回来
        if (ScanForSosMessage()) return true;

        _sosNextScanUtc = DateTime.UtcNow.AddSeconds(30);
        Log("sos UNAVAILABLE -> 播放可以停不了（!noisy 只能关图）");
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
        Log("sos scan done: found=[" + string.Join(", ", hits) + "]"
            + " -> id=" + _sosMessageId + " field='" + _sosGuidField + "'");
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

            // 真实字段才能写进去；写别的会抛 NativeException。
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

    private void TryProbeCreate(string how, Func<UserMessage> factory, List<(string, UserMessage)> sink)
    {
        try { sink.Add((how, factory())); }
        catch (Exception ex) { Log("sos probe " + how + " threw " + ex.GetType().Name + " " + ex.Message); }
    }

    public override void Unload(bool hotReload)
    {
        Log("unloading");
        StopLoops();
        _httpServer?.Stop();
        _httpServer = null;
    }

    // ---------------------------------------------------------------- 日志

    private void Log(string message)
    {
        if (!_cfg.DebugLog) return;
        string line = DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + " | " + message;
        try { Console.WriteLine("[SniperSpotlight] " + message); } catch { }
        if (_logPath.Length == 0) return;
        try
        {
            lock (_logSync)
            {
                var fi = new FileInfo(_logPath);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024)
                {
                    string old = _logPath + ".old";
                    try { if (File.Exists(old)) File.Delete(old); } catch { }
                    try { File.Move(_logPath, old); } catch { }
                }
                File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch { }
    }

    // ---------------------------------------------------------------- 配置 / 资源

    private void LoadConfig()
    {
        try
        {
            string path = Path.Combine(ModuleDirectory, "config.json");
            if (File.Exists(path))
            {
                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var loaded = System.Text.Json.JsonSerializer.Deserialize<PluginConfig>(File.ReadAllText(path), options);
                if (loaded != null) _cfg = loaded;
            }
            else
            {
                File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(_cfg, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch
        {
            // 配置读不到时用内置默认值
        }
    }

    private void StartImageServer()
    {
        try
        {
            _httpServer = new HttpImageServer(ModuleDirectory, _cfg.ImageHttpPort, Log);
            Log("image server listening on 0.0.0.0:" + _cfg.ImageHttpPort);
        }
        catch (Exception ex)
        {
            Log("image server FAILED to start: " + ex.Message);
            _httpServer = null;
        }
    }

    private void LoadImageResources()
    {
        _imageUrls.Clear();
        // 内网穿透：优先用内嵌 base64 data URI，图片随游戏数据走，不依赖 HTTP 端口。
        if (_cfg.UseEmbeddedImage)
        {
            _imageUrls["success"] = ResolveEmbeddedImage(_cfg.SuccessImageEmbedded, _cfg.SuccessImage);
            _imageUrls["miss"] = ResolveEmbeddedImage(_cfg.MissImageEmbedded, _cfg.MissImage);
        }
        else
        {
            _imageUrls["success"] = ResolveImage(_cfg.SuccessImage);
            _imageUrls["miss"] = ResolveImage(_cfg.MissImage);
        }
        _imageUrls.TryGetValue("success", out var s);
        _imageUrls.TryGetValue("miss", out var m);
        Log("image url success=" + (s != null ? s.Substring(0, Math.Min(60, s.Length)) : "(null)"));
        Log("image url miss=" + (m != null ? m.Substring(0, Math.Min(60, m.Length)) : "(null)"));
    }

    /// <summary>把本地图片读成 base64 data URI；文件缺失时回退到普通 ResolveImage。</summary>
    private string ResolveEmbeddedImage(string embeddedName, string fallbackValue)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(embeddedName)) return ResolveImage(fallbackValue);
            string path = Path.IsPathRooted(embeddedName) ? embeddedName : Path.Combine(ModuleDirectory, embeddedName);
            if (!File.Exists(path)) return ResolveImage(fallbackValue);

            byte[] bytes = File.ReadAllBytes(path);
            string mime = GuessImageMime(bytes, path);
            string dataUri = "data:" + mime + ";base64," + Convert.ToBase64String(bytes);
            Log("embedded image '" + embeddedName + "' -> " + mime + ", " + bytes.Length + " bytes (data uri " + dataUri.Length + " chars)");
            return dataUri;
        }
        catch (Exception ex)
        {
            Log("embedded image failed: " + ex.GetType().Name + " " + ex.Message);
            return ResolveImage(fallbackValue);
        }
    }

    /// <summary>按文件头探测图片 MIME（配置里叫 .png 但实际是 webp/jpg 的情况也要正确）。</summary>
    private static string GuessImageMime(byte[] bytes, string path)
    {
        if (bytes != null && bytes.Length >= 12)
        {
            // RIFF....WEBP
            if (bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
                && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50)
                return "image/webp";
            // JPEG FF D8
            if (bytes[0] == 0xFF && bytes[1] == 0xD8) return "image/jpeg";
            // PNG 89 50 4E 47
            if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
            // GIF
            if (bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46) return "image/gif";
        }
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".jpg" || ext == ".jpeg") return "image/jpeg";
        if (ext == ".webp") return "image/webp";
        if (ext == ".gif") return "image/gif";
        return "image/png";
    }

    private string ResolveImage(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("s2r://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return value;
        }

        try
        {
            string path = Path.IsPathRooted(value) ? value : Path.Combine(ModuleDirectory, value);
            if (File.Exists(path))
            {
                string host = _cfg.ImageHttpHost;
                if (string.IsNullOrWhiteSpace(host)) host = DetectLanIp();
                string name = Path.GetFileName(path);
                string ver = File.GetLastWriteTimeUtc(path).Ticks.ToString();
                return "http://" + host + ":" + _cfg.ImageHttpPort + "/" + Uri.EscapeDataString(name)
                    + "?v=" + _assetVersion + "." + ver;
            }
            Log("image file missing: " + path);
        }
        catch { }
        return value;
    }

    private static string DetectLanIp()
    {
        try
        {
            var addresses = Dns.GetHostAddresses(Dns.GetHostName());
            foreach (var ip in addresses)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork
                    && !IPAddress.IsLoopback(ip)
                    && !ip.ToString().StartsWith("169.254"))
                {
                    return ip.ToString();
                }
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private void OnMapStart(string mapName)
    {
        Log("map_start " + mapName);
        HardReset("map_start");
        // 换图后 usermessage 表可能重建：只在还没就绪时补探，
        // 已就绪的结果不清掉，免得换图后 1 秒内的击杀又停不了。
        if (_sosGuidField.Length == 0)
        {
            _sosProbeAttempts = 0;
            _sosNextScanUtc = DateTime.MinValue;
            ScheduleSosProbe(1.0f);
        }
    }

    /// <summary>Custom HUD 是客户端静态 Panorama 布局，只在状态变化时更新，不再每 tick 重发图片 HTML。</summary>
    private void OnTick()
    {
        if (_mode == SpotlightMode.None || !_cfg.ShowCenterImage) return;

        var owner = Utilities.GetPlayerFromSlot(_ownerSlot);
        if (owner == null || !owner.IsValid)
        {
            Log("owner slot " + _ownerSlot + " gone -> reset state");
            _mode = SpotlightMode.None;
            _ownerSlot = -1;
            _imageUntil = DateTime.MinValue;
            return;
        }

        if (DateTime.UtcNow > _imageUntil)
        {
            Log("image expired (" + _mode + " slot " + _ownerSlot + ") -> clear");
            ClearImage();
            if (_cfg.StopMusicWhenImageExpires) StopMusicForOwner(true);
            _mode = SpotlightMode.None;
            _ownerSlot = -1;
            return;
        }

        // CustomHudLayout 会保持客户端面板状态，直到显式清除或到期；无需重复发送图片。
        // 只有 HUD entity 创建失败或明确关闭 Custom HUD 时才走旧 CenterHtml 兼容刷新。
        if (_cfg.UseCustomHud && EnsureCustomHud()) return;
        int interval = _cfg.ImageRefreshTicks > 0 ? _cfg.ImageRefreshTicks : 8;
        if (++_tickCounter < interval) return;
        _tickCounter = 0;
        ShowImage(_mode);
    }

    // ---------------------------------------------------------------- 游戏事件

    private HookResult OnPlayerDeath(EventPlayerDeath @event, GameEventInfo info)
    {
        var attacker = @event.Attacker;
        string weapon = @event.Weapon ?? "(null)";

        Log("player_death attacker=" + (attacker == null ? "null" : attacker.Slot.ToString())
            + " bot=" + (attacker == null ? "?" : attacker.IsBot.ToString())
            + " weapon=" + weapon + " hs=" + @event.Headshot);

        if (attacker == null || !attacker.IsValid || attacker.IsBot) return HookResult.Continue;
        if (!IsSniperWeapon(weapon)) return HookResult.Continue;
        if (_cfg.OnlyHeadshot && !@event.Headshot) return HookResult.Continue;

        CancelPendingShots(attacker.Slot);
        MarkHit(attacker.Slot);
        Activate(attacker, SpotlightMode.Success);
        return HookResult.Continue;
    }

    private HookResult OnWeaponFire(EventWeaponFire @event, GameEventInfo info)
    {
        var player = @event.Userid;
        if (player == null || !player.IsValid || player.IsBot) return HookResult.Continue;
        string weapon = @event.Weapon ?? "(null)";
        if (!IsSniperWeapon(weapon)) return HookResult.Continue;

        Log("weapon_fire slot=" + player.Slot + " weapon=" + weapon
            + " sinceRoundStart=" + (DateTime.UtcNow - _roundStartUtc).TotalSeconds.ToString("0.0") + "s");

        ScheduleMissCheck(player.Slot);
        return HookResult.Continue;
    }

    private HookResult OnBulletDamage(EventBulletDamage @event, GameEventInfo info)
    {
        var attacker = @event.Attacker;
        if (attacker == null || !attacker.IsValid || attacker.IsBot) return HookResult.Continue;
        MarkHit(attacker.Slot);
        return HookResult.Continue;
    }

    /// <summary>
    /// 回合结束立即清图并停掉所有狙击音乐。音频锁保持到下一次真实狙杀事件。
    /// </summary>
    private HookResult OnRoundEnd(EventRoundEnd @event, GameEventInfo info)
    {
        Log("round_end");
        ResetPerRoundState();
        _roundEndAudioLock = true;
        ClearImage();
        StopMusicForEveryone();
        _mode = SpotlightMode.None;
        _ownerSlot = -1;
        _previewSlot = -1;
        _imageUntil = DateTime.MinValue;
        return HookResult.Continue;
    }

    private HookResult OnRoundStart(EventRoundStart @event, GameEventInfo info)
    {
        Log("round_start");
        ResetPerRoundState();
        return HookResult.Continue;
    }

    private void StopMusicForEveryone()
    {
        foreach (var player in Utilities.GetPlayers())
        {
            if (player == null || !player.IsValid || player.IsBot) continue;
            try { StopMusicForPlayer(player, true); }
            catch (Exception ex) { Log("round-end stop failed slot=" + player.Slot + ": " + ex.GetType().Name + " " + ex.Message); }
            // 工坊包里的 csgo_music/stop_music 静音事件可停掉走客户端 play 的旧曲，
            // 也覆盖没有可用 SosStopSoundEvent guid 的情况。
            if (!string.IsNullOrWhiteSpace(_cfg.RoundEndStopSoundEvent))
            {
                try
                {
                    uint stopGuid = player.EmitSound(_cfg.RoundEndStopSoundEvent,
                        new RecipientFilter(new[] { player.Slot }), 1.0f, 1.0f);
                    Log("round-end stop event slot=" + player.Slot + " guid=" + stopGuid);
                }
                catch (Exception ex) { Log("round-end stop event failed slot=" + player.Slot + ": " + ex.GetType().Name + " " + ex.Message); }
            }
        }
        _musicPlayedThisRound = SpotlightMode.None;
        _musicPlayTimer?.Kill();
        _musicPlayTimer = null;
    }

    /// <summary>把当前展示的存活时间压到 CelebrationGraceSeconds 之内（只缩短，不延长）。</summary>
    private void CapSpotlightLife(string why)
    {
        if (_mode == SpotlightMode.None) return;
        if (_cfg.ImageDurationSeconds > 0) return; // 固定时长的模式不动
        var cap = DateTime.UtcNow.AddSeconds(Math.Max(0.5f, _cfg.CelebrationGraceSeconds));
        if (_imageUntil > cap)
        {
            _imageUntil = cap;
            Log("spotlight life capped by " + why + " -> " + _cfg.CelebrationGraceSeconds + "s");
        }
    }

    private void ResetPerRoundState()
    {
        foreach (var pending in _pendingShots.Values) pending.CheckTimer?.Kill();
        _pendingShots.Clear();
        _hits.Clear();
        _musicPlayedThisRound = SpotlightMode.None;
        // 小写 !noisy 只静音当前展示，回合切换就恢复所有人（大写永久禁用不在这清）。
        _mutedSlots.Clear();
        _roundStartUtc = DateTime.UtcNow;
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

    private static bool IsSniperWeapon(string weapon)
    {
        if (string.IsNullOrEmpty(weapon)) return false;
        weapon = weapon.ToLowerInvariant();
        return weapon.Contains("awp") || weapon.Contains("ssg08") || weapon.Contains("scout");
    }

    private void MarkHit(int slot) => _hits[slot] = DateTime.UtcNow;

    private void CancelPendingShots(int slot)
    {
        if (_pendingShots.TryGetValue(slot, out var pending))
        {
            pending.CheckTimer?.Kill();
            _pendingShots.Remove(slot);
            Log("cancel pending miss check slot=" + slot);
        }
    }

    private void ScheduleMissCheck(int slot)
    {
        if ((DateTime.UtcNow - _roundStartUtc).TotalSeconds < _cfg.MissIgnoreAfterRoundStartSeconds)
        {
            Log("miss check skipped (round start window) slot=" + slot);
            return;
        }

        if (_pendingShots.TryGetValue(slot, out var previous)) previous.CheckTimer?.Kill();

        DateTime shotTime = DateTime.UtcNow;
        var pending = new PendingShot();
        pending.CheckTimer = AddTimer(Math.Max(0.05f, _cfg.MissDetectDelaySeconds), () =>
        {
            _pendingShots.Remove(slot);
            if (_hits.TryGetValue(slot, out DateTime hitTime) && hitTime >= shotTime)
            {
                Log("miss check -> hit, skip slot=" + slot);
                return;
            }
            var owner = Utilities.GetPlayerFromSlot(slot);
            if (owner == null || !owner.IsValid || owner.IsBot)
            {
                Log("miss check -> owner gone slot=" + slot);
                return;
            }
            Log("miss check -> MISS slot=" + slot);
            Activate(owner, SpotlightMode.Miss);
        });
        _pendingShots[slot] = pending;
    }

    private void Activate(CCSPlayerController trigger, SpotlightMode mode, bool preview = false)
    {
        if (trigger == null) return;

        if (!preview && mode == _mode && trigger.Slot == _ownerSlot)
        {
            // 同一个人、同一套内容：图片继续挂着就行，不用重设状态。
            // 但如果上一首已经播完了，这里要允许"再播一次"（否则一回合只能听到一次）。
            bool musicFinished = _musicPlayedThisRound == SpotlightMode.None;
            Log("Activate SAME " + mode + " slot=" + trigger.Slot + " musicFinished=" + musicFinished);
            ShowImage(mode);
            if (musicFinished && _cfg.ReplayAfterMusicEnds)
            {
                _musicPlayedThisRound = mode;
                try { StartMusic(trigger, mode, trigger.Slot); }
                catch (Exception ex) { Log("replay failed: " + ex.GetType().Name + " " + ex.Message); }
            }
            return;
        }

        // 能精准停止（有 guid）才允许中途换曲；否则沿用"一回合只响第一首"，
        // 免得两首歌叠在一起放。
        bool canSwitch = _guidPlayback;
        bool wantMusic = preview || canSwitch || !_cfg.MusicOncePerRoundWhenUnstoppable
            || _musicPlayedThisRound == SpotlightMode.None;

        Log("Activate " + mode + " slot=" + trigger.Slot + " (prev=" + _mode + "/" + _ownerSlot + ")"
            + (preview ? " [preview]" : "") + " wantMusic=" + wantMusic + " guidPlayback=" + _guidPlayback);

        // 新的狙击事件 = 新的一次展示：此前小写 !noisy 静音的玩家自动恢复（大写永久禁用不受影响）。
        if (!preview)
        {
            _mutedSlots.Clear();
            _roundEndAudioLock = false;
        }

        int slot = trigger.Slot;
        _ownerSlot = slot;
        _previewSlot = preview ? slot : -1;
        _mode = mode;
        _imageUntil = preview
            ? DateTime.UtcNow.AddSeconds(Math.Max(1f, _cfg.PreviewSeconds))
            : (_cfg.ImageDurationSeconds > 0 ? DateTime.UtcNow.AddSeconds(_cfg.ImageDurationSeconds) : DateTime.MaxValue);
        _tickCounter = _cfg.ImageRefreshTicks;

        // 图片先落地：音乐那一路哪怕整段崩掉（JIT 期异常抓不住），图也不会跟着消失。
        ShowImage(mode);

        if (!wantMusic) return;

        _musicPlayedThisRound = mode;
        try
        {
            StartMusic(trigger, mode, slot);
        }
        catch (Exception ex)
        {
            Log("music path failed (image kept): " + ex.GetType().Name + " " + ex.Message);
        }
    }

    /// <summary>停旧曲 + 延迟起播新曲。整体被 Activate 用 try 包住，出事只影响音乐。</summary>
    private void StartMusic(CCSPlayerController trigger, SpotlightMode mode, int slot)
    {
        // 直接停"触发者自己"上一首（不再用 _ownerSlot 反查，旧值可能是 -1 导致空转）
        StopMusicForPlayer(trigger, false);

        _musicPlayTimer?.Kill();
        _musicPlayTimer = AddTimer(Math.Max(0.02f, _cfg.MusicStartDelaySeconds), () =>
        {
            _musicPlayTimer = null;
            if (_mode != mode || _ownerSlot != slot)
            {
                Log("music timer dropped (state " + _mode + "/" + _ownerSlot + ", wanted " + mode + "/" + slot + ")");
                return;
            }
            try
            {
                PlayMusic(mode);
            }
            catch (Exception ex)
            {
                Log("PlayMusic failed: " + ex.GetType().Name + " " + ex.Message);
            }
        });
    }

    // ---------------------------------------------------------------- 聊天命令

    private void OnPlayerChat(CCSPlayerController player, string message, bool teamChat)
    {
        if (player == null || !player.IsValid || player.IsBot) return;
        if (string.IsNullOrWhiteSpace(message)) return;

        string text = message.Trim();
        if (text.Length < 2) return;
        char c = text[0];
        if (c != '!' && c != '.' && c != '/') return;

        string cmd = text.Substring(1).Trim();
        Log("chat command '" + cmd + "' from slot " + player.Slot);

        if (string.Equals(cmd, _cfg.NoisyCommand, StringComparison.OrdinalIgnoreCase))
        {
            // 只影响发送者自己，其他玩家的图片/音乐照常。
            // 全大写 !NOISY = 该玩家永久禁用/恢复；其它大小写 = 本次展示静音该玩家。
            int slot = player.Slot;
            if (IsAllUpper(cmd))
            {
                bool nowDisabled = !_permDisabledSlots.Contains(slot);
                if (nowDisabled) _permDisabledSlots.Add(slot);
                else
                {
                    _permDisabledSlots.Remove(slot);
                    _mutedSlots.Remove(slot);
                }
                SilenceFor(player);
                player.PrintToChat(nowDisabled
                    ? $" {ChatColors.GREEN}[狙击] {ChatColors.WHITE}已为你关闭狙击音乐（只影响你自己），再输一次 {ChatColors.RED}!NOISY{ChatColors.WHITE} 恢复。"
                    : $" {ChatColors.GREEN}[狙击] {ChatColors.WHITE}已为你恢复狙击音乐。");
                Log("sniper permanent disable=" + nowDisabled + " for slot " + slot + " (others unaffected)");
            }
            else
            {
                if (!_permDisabledSlots.Contains(slot)) _mutedSlots.Add(slot);
                SilenceFor(player);
                player.PrintToChat($" {ChatColors.GREEN}[狙击] {ChatColors.WHITE}已为你静音，下一次狙击事件自动恢复（其他人不受影响）。");
            }
            return;
        }
        if (string.Equals(cmd, "snipnb", StringComparison.OrdinalIgnoreCase))
        {
            PreviewFor(player, SpotlightMode.Success);
            return;
        }
        if (string.Equals(cmd, "snipsb", StringComparison.OrdinalIgnoreCase))
        {
            PreviewFor(player, SpotlightMode.Miss);
            return;
        }
        if (string.Equals(cmd, "imgtoggle", StringComparison.OrdinalIgnoreCase))
        {
            _cfg.UseEmbeddedImage = !_cfg.UseEmbeddedImage;
            LoadImageResources();
            player.PrintToChat(_cfg.UseEmbeddedImage
                ? $" {ChatColors.GREEN}[狙击] {ChatColors.WHITE}图片=内嵌(base64)，走游戏隧道，不依赖端口；用 !snipnb 测试。"
                : $" {ChatColors.GREEN}[狙击] {ChatColors.WHITE}图片=HTTP端口模式（仅局域网有效）；用 !snipnb 测试。");
            Log("imgtoggle -> UseEmbeddedImage=" + _cfg.UseEmbeddedImage);
        }
    }

    private void PreviewFor(CCSPlayerController player, SpotlightMode mode)
    {
        if (player == null || !player.IsValid || player.IsBot) return;
        Log("preview " + mode + " for slot " + player.Slot);
        Activate(player, mode, true);
    }

    /// <summary>
    /// !noisy：只给发送者本人停音乐（guid 精准停 + 兜底命令）并清掉他自己的图片。
    /// 不动全局 _mode/_ownerSlot/公共计时器——其他玩家的图片和音乐继续照常播放。
    /// </summary>
    private void SilenceFor(CCSPlayerController player)
    {
        Log("noisy from slot " + player.Slot + " (owner=" + _ownerSlot + " mode=" + _mode + ")");

        try { player.PrintToCenterHtml(string.Empty, 1); } catch { }

        // 只清这个玩家自己的 guid，别让公共 musicEndTimer 停掉别人的歌。
        try { StopMusicForPlayer(player, true); }
        catch (Exception ex) { Log("noisy stop failed: " + ex.GetType().Name + " " + ex.Message); }
    }

    private void OnNoisyCommand(CCSPlayerController player, CommandInfo info)
    {
        if (player == null || !player.IsValid || player.IsBot) return;
        SilenceFor(player);
    }

    private void OnPreviewNbCommand(CCSPlayerController player, CommandInfo info) => PreviewFor(player, SpotlightMode.Success);
    private void OnPreviewSbCommand(CCSPlayerController player, CommandInfo info) => PreviewFor(player, SpotlightMode.Miss);

    // ---------------------------------------------------------------- 音乐

    private List<CCSPlayerController> GetRecipients()
    {
        var result = new List<CCSPlayerController>();

        // 预览命令只给触发者自己看/听。
        if (_previewSlot >= 0)
        {
            var preview = Utilities.GetPlayerFromSlot(_previewSlot);
            if (preview != null && preview.IsValid && !preview.IsBot) result.Add(preview);
            return result;
        }

        // ShowToAllPlayers：5v5 全场真人玩家都能看到图片、听到音乐。
        // 图片是内嵌 data URI 随游戏数据走现有 UDP 隧道；音乐走工坊包客户端自动下载。
        if (_cfg.ShowToAllPlayers)
        {
            foreach (var player in Utilities.GetPlayers())
            {
                if (player == null || !player.IsValid || player.IsBot) continue;
                // 自己 !noisy / !NOISY 屏蔽的玩家，不给他发图片和音乐。
                if (IsSuppressed(player.Slot)) continue;
                result.Add(player);
            }
            return result;
        }

        var owner = Utilities.GetPlayerFromSlot(_ownerSlot);
        if (owner == null || !owner.IsValid || owner.IsBot) return result;
        if (!IsSuppressed(owner.Slot)) result.Add(owner);

        if (_cfg.IncludeTeammates)
        {
            foreach (var player in Utilities.GetPlayers())
            {
                if (player == null || !player.IsValid || player.IsBot) continue;
                if (player.Slot == _ownerSlot) continue;
                if (IsSuppressed(player.Slot)) continue;
                if (player.Team != owner.Team) continue;
                result.Add(player);
            }
        }
        return result;
    }

    private void PlayMusic(SpotlightMode mode)
    {
        if (_roundEndAudioLock)
        {
            Log("PlayMusic SKIP - round-end audio lock is active");
            return;
        }
        // 已按玩家在 GetRecipients() 里过滤掉 !noisy / !NOISY 屏蔽者，其他人照常播放。
        var recipients = GetRecipients();
        if (recipients.Count == 0)
        {
            Log("PlayMusic " + mode + " SKIP - no recipients");
            return;
        }

        foreach (var player in recipients)
        {
            PlayMusicFor(player, mode);
        }
    }

    private void PlayMusicFor(CCSPlayerController player, SpotlightMode mode)
    {
        string eventName = mode == SpotlightMode.Miss ? _cfg.MissSoundEvent : _cfg.SuccessSoundEvent;
        string fileCmd = mode == SpotlightMode.Miss ? _cfg.MissSoundCommand : _cfg.SuccessSoundCommand;
        PlayMusicForPlayer(player, mode, eventName, fileCmd);
    }

    private void PlayMusicForPlayer(CCSPlayerController player, SpotlightMode mode, string eventName, string fileCmd)
    {
        if (_roundEndAudioLock) return;
        bool played = false;

        if (_cfg.UseEmitSound && !string.IsNullOrWhiteSpace(eventName))
        {
            uint guid = 0;
            // 关键：emit 走独立方法 + 双重 try。上次就是因为 PlayerPawn 的桩签名写错，
            // MissingMethodException 在 JIT 阶段抛出，整条 PlayMusicForPlayer 直接判死，
            // 连下面的 play 回退都没执行，结果两种声音全哑。现在崩也只崩这一小段。
            try
            {
                guid = TryEmitSound(player, eventName);
            }
            catch (Exception ex)
            {
                Log("emit unusable slot=" + player.Slot + ": " + ex.GetType().Name + " " + ex.Message);
                guid = 0;
            }

            Log("PlayMusic emit '" + eventName + "' slot=" + player.Slot + " guid=" + guid);
            if (guid != 0)
            {
                _playGuids[player.Slot] = guid;
                _guidPlayback = true;
                played = true;
                ScheduleMusicEnd(player.Slot, mode, "emit");
            }
        }

        if (!played && _cfg.FallbackToClientPlay && !string.IsNullOrWhiteSpace(fileCmd))
        {
            try
            {
                player.ExecuteClientCommand(fileCmd);
                Log("PlayMusic fallback client cmd='" + fileCmd + "' slot=" + player.Slot + " (" + mode + ")");
                ScheduleMusicEnd(player.Slot, mode, "client-play");
            }
            catch (Exception ex)
            {
                Log("PlayMusic fallback failed: " + ex.Message);
            }
            _playGuids.Remove(player.Slot);
            _guidPlayback = false;
        }
    }

    /// <summary>
    /// 按曲长计时：一首播完就当作"这一次结束了"——清掉 guid（不再对死 guid 发停止），
    /// 并且（默认）允许下一次狙到/空枪重新从头播。这样"播完"和"狙空切换"两条都不会卡住。
    /// </summary>
    private void ScheduleMusicEnd(int slot, SpotlightMode mode, string how)
    {
        if (_musicEndTimers.TryGetValue(slot, out var old)) old?.Kill();
        _musicEndTimers.Remove(slot);

        float duration = mode == SpotlightMode.Miss ? _cfg.MissMusicSeconds : _cfg.SuccessMusicSeconds;
        if (duration <= 0) return;

        var timer = AddTimer(duration, () =>
        {
            _musicEndTimers.Remove(slot);
            bool had = _playGuids.Remove(slot);
            bool isCurrent = _ownerSlot == slot && _mode == mode;
            if (isCurrent && _cfg.ReplayAfterMusicEnds) _musicPlayedThisRound = SpotlightMode.None;
            Log("music ended (" + mode + "/" + how + ", " + duration + "s) slot=" + slot
                + " guidCleared=" + had + " current=" + isCurrent
                + " replay=" + _cfg.ReplayAfterMusicEnds);
        });
        _musicEndTimers[slot] = timer;
    }

    /// <summary>
    /// 单独承载 EmitSound：真实签名 uint EmitSound(string, RecipientFilter, float, float)。
    /// 音源直接挂在玩家控制器上（CCSPlayerController 继承 CBaseEntity），不碰 PlayerPawn，
    /// 避免桩/真实元数据不一致再引发 JIT 期 MissingMethodException。
    /// </summary>
    private uint TryEmitSound(CCSPlayerController player, string eventName)
    {
        var rf = new RecipientFilter(new[] { player.Slot });
        return player.EmitSound(eventName, rf, 1.0f, 1.0f);
    }

    private void StopMusicForOwner(bool aggressive)
    {
        List<CCSPlayerController> targets;
        try { targets = GetRecipients(); }
        catch { return; }
        foreach (var player in targets)
        {
            try { StopMusicForPlayer(player, aggressive); }
            catch (Exception ex) { Log("stop owner failed: " + ex.GetType().Name + " " + ex.Message); }
        }
    }

    private void StopMusicForPlayer(CCSPlayerController player, bool aggressive)
    {
        if (player == null || !player.IsValid) return;

        if (_musicEndTimers.TryGetValue(player.Slot, out var endTimer)) endTimer?.Kill();
        _musicEndTimers.Remove(player.Slot);

        bool stopped = false;
        if (_cfg.UseSosStop && _playGuids.TryGetValue(player.Slot, out uint guid) && guid != 0)
        {
            stopped = SendSosStop(player, guid);
        }
        _playGuids.Remove(player.Slot);

        if (!stopped)
        {
            // 没有 guid（走的是 play 回退）时，只能靠客户端命令碰运气：
            // stop 可能被 FCVAR 拦（和 stopsound 一样），所以再可选补一条 snd_restart。
            if (!string.IsNullOrWhiteSpace(_cfg.StopSoundCommand))
            {
                try
                {
                    player.ExecuteClientCommand(_cfg.StopSoundCommand);
                    Log("stop fallback cmd='" + _cfg.StopSoundCommand + "' slot=" + player.Slot);
                }
                catch { }
            }
            if (aggressive && _cfg.AggressiveStopFallback)
            {
                int slot = player.Slot;
                AddTimer(0.6f, () =>
                {
                    var p = Utilities.GetPlayerFromSlot(slot);
                    if (p == null || !p.IsValid)
                    {
                        Log("aggressive stop timer dropped slot=" + slot);
                        return;
                    }
                    try { p.ExecuteClientCommand("snd_restart"); } catch { }
                    Log("aggressive stop: snd_restart sent to slot " + slot);
                });
            }
        }
        else
        {
            Log("stop via sos guid ok slot=" + player.Slot);
        }
    }

    /// <summary>SosStopSoundEvent：按 soundevent_guid 停掉某一个客户端上的一条音效实例。</summary>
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

    // ---------------------------------------------------------------- 图片

    private void ShowImage(SpotlightMode mode)
    {
        if (!_cfg.ShowCenterImage) return;
        if (_cfg.UseCustomHud && EnsureCustomHud())
        {
            var recipients = GetRecipients();
            var nextSlots = new HashSet<int>();
            foreach (var player in recipients)
            {
                if (player == null || !player.IsValid || player.IsBot) continue;
                nextSlots.Add(player.Slot);
                try
                {
                    _customHud.SetHasClassForPlayer(player, "spotlight_root", "Visible", true);
                    _customHud.SetHasClassForPlayer(player, "spotlight_image", "Miss", mode == SpotlightMode.Miss);
                }
                catch (Exception ex) { Log("custom HUD show failed slot=" + player.Slot + ": " + ex.GetType().Name + " " + ex.Message); }
            }

            // 清理上一个目标留下的 per-player 状态，尤其是 ShowToAllPlayers=false 时。
            foreach (int oldSlot in _hudVisibleSlots)
            {
                if (nextSlots.Contains(oldSlot)) continue;
                var oldPlayer = Utilities.GetPlayerFromSlot(oldSlot);
                if (oldPlayer == null || !oldPlayer.IsValid) continue;
                try { _customHud.SetHasClassForPlayer(oldPlayer, "spotlight_root", "Visible", false); }
                catch { }
            }
            _hudVisibleSlots.Clear();
            foreach (int slot in nextSlots) _hudVisibleSlots.Add(slot);
            Log("custom HUD image shown mode=" + mode + " recipients=" + nextSlots.Count);
            return;
        }

        // 兼容开关关闭/实体创建失败时的旧 CenterHtml 路径。
        string key = mode == SpotlightMode.Miss ? "miss" : "success";
        if (!_imageUrls.TryGetValue(key, out string url) || string.IsNullOrEmpty(url))
        {
            Log("ShowImage SKIP - no url for key '" + key + "'");
            return;
        }

        string html = _cfg.ImageHtmlTemplate
            .Replace("{url}", url)
            .Replace("{width}", _cfg.ImageWidth.ToString())
            .Replace("{height}", _cfg.ImageHeight > 0 ? "height='" + _cfg.ImageHeight + "'" : "")
            .Replace("{top}", "0")
            .Replace("{right}", "0");

        int duration = 2;
        var recipients = GetRecipients();
        foreach (var player in recipients)
        {
            try { player.PrintToCenterHtml(html, duration); _legacyHtmlVisible = true; } catch { }
        }
    }

    private void ClearImage()
    {
        if (_customHud != null && _customHud.IsValid)
        {
            foreach (var player in Utilities.GetPlayers())
            {
                if (player == null || !player.IsValid || player.IsBot) continue;
                try { _customHud.SetHasClassForPlayer(player, "spotlight_root", "Visible", false); }
                catch { }
            }
            _hudVisibleSlots.Clear();
            if (_legacyHtmlVisible)
            {
                foreach (var player in Utilities.GetPlayers())
                {
                    if (player == null || !player.IsValid || player.IsBot) continue;
                    try { player.PrintToCenterHtml(string.Empty, 1); } catch { }
                }
                _legacyHtmlVisible = false;
            }
            return;
        }

        // 广播模式下图片发给了全体，清屏也要清全体；否则别人屏幕上会残留空框。
        if (_cfg.ShowToAllPlayers || _previewSlot < 0)
        {
            foreach (var player in Utilities.GetPlayers())
            {
                if (player == null || !player.IsValid || player.IsBot) continue;
                try { player.PrintToCenterHtml(string.Empty, 1); } catch { }
            }
            return;
        }

        var owner = Utilities.GetPlayerFromSlot(_previewSlot);
        if (owner != null && owner.IsValid && !owner.IsBot)
        {
            try { owner.PrintToCenterHtml(string.Empty, 1); } catch { }
        }
    }

    private bool EnsureCustomHud()
    {
        if (!_cfg.UseCustomHud) return false;
        if (_customHud != null && _customHud.IsValid) return true;
        if (_customHudCreationFailed) return false;
        try
        {
            using (var keyValues = new CEntityKeyValues())
            {
                keyValues.SetString("targetname", "sniperspotlight_custom_hud");
                keyValues.SetString("layout", _cfg.CustomHudLayout);
                _customHud = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
                if (_customHud == null)
                {
                    _customHudCreationFailed = true;
                    Log("custom HUD entity creation returned null; using CenterHtml fallback");
                    return false;
                }
                _customHud.DispatchSpawn(keyValues);
            }
            Log("custom HUD entity ready layout=" + _cfg.CustomHudLayout);
            return true;
        }
        catch (Exception ex)
        {
            _customHudCreationFailed = true;
            Log("custom HUD entity creation failed: " + ex.GetType().Name + " " + ex.Message + "; using CenterHtml fallback");
            return false;
        }
    }

    private void StopLoops()
    {
        _imageTimer?.Kill();
        _imageTimer = null;
        _musicPlayTimer?.Kill();
        _musicPlayTimer = null;
        foreach (var t in _musicEndTimers.Values) t?.Kill();
        _musicEndTimers.Clear();
    }

    /// <summary>换图 / 插件重载时的硬复位。</summary>
    private void HardReset(string why)
    {
        StopMusicForOwner(true);
        StopLoops();
        ResetPerRoundState();
        _imageUntil = DateTime.MinValue;
        _tickCounter = 0;
        ClearImage();
        Log("HardReset (" + why + ") mode=" + _mode + " owner=" + _ownerSlot);
        _ownerSlot = -1;
        _mode = SpotlightMode.None;
    }

    /// <summary>极简 HTTP 服务：只提供插件目录里的图片文件，避免 base64 超限导致空框。</summary>
    private sealed class HttpImageServer
    {
        private readonly string _directory;
        private readonly TcpListener _listener;
        private readonly Thread _thread;
        private readonly Action<string> _log;
        private volatile bool _running = true;

        public HttpImageServer(string directory, int port, Action<string> log)
        {
            _directory = directory;
            _log = log;
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Start();
            _thread = new Thread(Loop) { IsBackground = true };
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            try { _listener.Stop(); } catch { }
        }

        private void Loop()
        {
            while (_running)
            {
                try
                {
                    using (var client = _listener.AcceptTcpClient())
                    using (var stream = client.GetStream())
                    {
                        var buffer = new byte[4096];
                        int count = stream.Read(buffer, 0, buffer.Length);
                        if (count <= 0) continue;
                        string request = Encoding.ASCII.GetString(buffer, 0, count);
                        string[] parts = request.Split(' ');
                        string raw = parts.Length > 1 ? parts[1] : string.Empty;
                        string path = Uri.UnescapeDataString(raw).TrimStart('/');
                        path = path.Split('?')[0];
                        if (string.IsNullOrEmpty(path) || path.Contains("..") || path.Contains("\\") || path.Contains("/"))
                        {
                            _log?.Invoke("HTTP " + raw + " -> rejected");
                            WriteStatus(stream, 400, "Bad Request");
                            continue;
                        }

                        string file = Path.Combine(_directory, path);
                        if (!File.Exists(file))
                        {
                            _log?.Invoke("HTTP " + raw + " -> 404");
                            WriteStatus(stream, 404, "Not Found");
                            continue;
                        }
                        byte[] data = File.ReadAllBytes(file);
                        string contentType = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
                            : path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ? "image/jpeg"
                            : path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ? "image/webp"
                            : "application/octet-stream";

                        string header = "HTTP/1.1 200 OK\r\nContent-Type: " + contentType
                            + "\r\nContent-Length: " + data.Length
                            + "\r\nAccess-Control-Allow-Origin: *"
                            + "\r\nCache-Control: public, max-age=86400"
                            + "\r\nLast-Modified: " + File.GetLastWriteTimeUtc(file).ToString("R")
                            + "\r\nConnection: close\r\n\r\n";
                        byte[] head = Encoding.ASCII.GetBytes(header);
                        stream.Write(head, 0, head.Length);
                        stream.Write(data, 0, data.Length);
                        _log?.Invoke("HTTP " + raw + " -> 200 " + data.Length + "B " + contentType);
                    }
                }
                catch
                {
                    if (!_running) return;
                }
            }
        }

        private static void WriteStatus(NetworkStream stream, int code, string reason)
        {
            try
            {
                byte[] body = Encoding.ASCII.GetBytes(code + " " + reason);
                string header = "HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: text/plain"
                    + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n";
                byte[] head = Encoding.ASCII.GetBytes(header);
                stream.Write(head, 0, head.Length);
                stream.Write(body, 0, body.Length);
            }
            catch { }
        }
    }
}
