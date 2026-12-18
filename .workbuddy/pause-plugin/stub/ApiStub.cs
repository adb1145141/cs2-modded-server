// 仅用于本地编译的 API 桩。签名按真实 CounterStrikeSharp.API.dll (1.0.381.0) 元数据核对。
// 不要部署这个程序集。
using System;
using System.Collections.Generic;

namespace CounterStrikeSharp.API
{
    public static class Server
    {
        public static void ExecuteCommand(string command) { }
        public static void PrintToChatAll(string message) { }
    }

    public static class Utilities
    {
        public static List<Core.CCSPlayerController> GetPlayers() => new List<Core.CCSPlayerController>();
        public static Core.CCSPlayerController GetPlayerFromSlot(int slot) => null;
        // 真实 API 1.0.381.0：static CCSGameRules GetGameRules()，签名字节 00 00 12 8340
        public static Core.CCSGameRules GetGameRules() => null;
    }
}

namespace CounterStrikeSharp.API.Modules.Timers
{
    public enum TimerFlags
    {
        REPEAT = 1,
        STOP_ON_MAPCHANGE = 2
    }

    public class Timer
    {
        public Timer(float interval, Action callback, TimerFlags? flags) { }
        public void Kill() { }
    }
}

namespace CounterStrikeSharp.API.Modules.Utils
{
    public class ResourceManifest
    {
        public void AddResource(string resourceName) { }
    }

    // 真实 API：CounterStrikeSharp.API.Modules.Utils.CHandle`1（TypeDef rid 29）
    public class CHandle<T> where T : class
    {
        public T Value => null;
        public bool IsValid => false;
        public int Raw => 0;
    }

    public class RecipientFilter
    {
        public RecipientFilter() { }
        public RecipientFilter(Core.CCSPlayerController[] players) { }
        public RecipientFilter(int[] slots) { }
        public RecipientFilter(ulong steamId) { }
        public static implicit operator RecipientFilter(Core.CCSPlayerController player) => new RecipientFilter();
    }

    public enum CsTeam
    {
        None = 0,
        Spectator = 1,
        Terrorist = 2,
        CounterTerrorist = 3
    }

    public static class ChatColors
    {
        public const string DEFAULT = "\x01";
        public const string WHITE = "\x02";
        public const string GREEN = "\x04";
        public const string LIGHTGREEN = "\x05";
        public const string LIGHTBLUE = "\x06";
        public const string GREY = "\x0D";
        public const string LIGHTGREY = "\x0E";
        public const string CYAN = "\x0F";
        public const string GOLD = "\x14";
        public const string RED = "\x0A";
    }
}

namespace CounterStrikeSharp.API.Modules.Commands
{
    // 真实 API：CounterStrikeSharp.API.Modules.Commands.CommandInfo
    // 嵌套委托 CommandCallback.Invoke 签名 blob = 20 02 01 12 83 48 12 82 8c
    //   20=HASTHIS 02=参数数2 01=返回VOID 12(CLASS TypeDef840=CCSPlayerController) 12(CLASS=CommandInfo)
    public class CommandInfo
    {
        public delegate void CommandCallback(Core.CCSPlayerController player, CommandInfo info);
    }
}

namespace CounterStrikeSharp.API.Modules.UserMessages
{
    // 真实 API：UserMessage 有 FromId(int)/FromPartialName(string)/HasField(string)/
    // SetUInt(string, uint, int?) —— 注意 Set*/Read* 都带一个 Nullable<int> index 参数
    // （blob 20 03 01 0e 09 15 11 <Nullable`1> 01 08），少写这个参数会在 JIT 期 MissingMethodException。
    public class UserMessage : IDisposable
    {
        public static UserMessage FromId(int id) => null;
        public static UserMessage FromPartialName(string name) => null;
        public static int FindIdByName(string name) => 0;
        public int Id => 0;
        public string Name => "";
        public string Type => "";
        public string DebugString => "";
        public bool HasField(string fieldName) => false;
        public void SetUInt(string fieldName, uint value, int? index = null) { }
        public void SetInt(string fieldName, int value, int? index = null) { }
        public void SetFloat(string fieldName, float value, int? index = null) { }
        public uint ReadUInt(string fieldName, int? index = null) => 0;
        public int ReadInt(string fieldName, int? index = null) => 0;
        public float ReadFloat(string fieldName, int? index = null) => 0;
        public Modules.Utils.RecipientFilter Recipients { get; set; }
        public void Send() { }
        public void Send(Modules.Utils.RecipientFilter recipients) { }
        public void ReleaseUnmanagedResources() { }
        public void Dispose() { }
    }
}

namespace CounterStrikeSharp.API.Core
{
    public enum HookMode { Pre, Post }
    public enum HookResult { Continue, Changed, Handled, Stop }
    public enum PlayerConnectedState
    {
        NeverConnected, Connected, Connecting, Reconnecting, Disconnecting, Disconnected, Reserved
    }

    public class GameEventInfo { }

    public class CEntityInstance
    {
        public bool IsValid => true;
    }

    public class CBaseEntity : CEntityInstance
    {
        // 真实签名 blob = 20 04 09 0e 12 80c4 0c 0c：
        //   uint EmitSound(string soundEventName, RecipientFilter recipients, float volume, float pitch)
        // 返回值为引擎侧 soundevent_guid，0 表示没播出去（事件名解析不到等）。
        public uint EmitSound(string soundEventName, Modules.Utils.RecipientFilter recipients, float volume, float pitch) => 0;
    }

    public class CBaseCombatCharacter : CBaseEntity { }

    public class CBasePlayerPawn : CBaseCombatCharacter { }

    // 真实 API：CounterStrikeSharp.API.Core.CCSPlayerPawn : CBasePlayerPawn（TypeDef rid 211）
    public class CCSPlayerPawn : CBasePlayerPawn { }

    public class CBasePlayerController : CBaseEntity
    {
        public string PlayerName { get; set; }
        public PlayerConnectedState Connected => PlayerConnectedState.Connected;
    }

    public class CCSPlayerController : CBasePlayerController
    {
        public bool IsBot => false;
        public int Slot => 0;
        public Modules.Utils.CsTeam Team => Modules.Utils.CsTeam.None;
        // 真实 API（dnfile 核对 1.0.381.0）：get_PlayerPawn -> Modules.Utils.CHandle<CCSPlayerPawn>
        public Modules.Utils.CHandle<CCSPlayerPawn> PlayerPawn => null;
        // 真实 API：get_PawnIsAlive -> bool
        public bool PawnIsAlive => false;
        // 真实 API：PrintToChat 声明在 CCSPlayerController 上（sig 20 01 01 0e），不在 CBasePlayerController。
        public void PrintToChat(string message) { }
        public void PrintToCenterHtml(string message) { }
        public void PrintToCenterHtml(string message, int duration) { }
        public void ExecuteClientCommand(string command) { }
        public void ExecuteClientCommandFromServer(string command) { }
    }

    // 真实 API：CCSGameRules 继承 CTeamplayRules -> ... -> CGameRules；
    // CGameRules.GamePaused 是实例属性，getter 签名字节 20 00 10 02 =
    // HASTHIS / 0 参数 / 返回 BYREF(bool)，所以必须声明成 ref bool（schema 字段都是引用返回）。
    public class CCSGameRules
    {
        private bool _gamePaused;
        private bool _matchWaitingForResume;
        private bool _freezePeriod;
        public ref bool GamePaused => ref _gamePaused;
        // 真实签名同为 instance byref ()：get_MatchWaitingForResume -> ref bool。
        // mp_pause_match 真正生效时置位的是这个（MatchWaitingForResume），不是 GamePaused。
        public ref bool MatchWaitingForResume => ref _matchWaitingForResume;
        // 真实签名同为 instance byref ()：get_FreezePeriod -> ref bool（m_bFreezePeriod）。
        // 回合开始冻结时间（含暂停生效期间）为 true，回合正式开打后为 false。
        public ref bool FreezePeriod => ref _freezePeriod;
    }

    public class EventPlayerDeath
    {
        public CCSPlayerController Attacker { get; set; }
        public bool Headshot { get; set; }
        public string Weapon { get; set; }
    }

    public class EventWeaponFire
    {
        public CCSPlayerController Userid { get; set; }
        public string Weapon { get; set; }
    }

    public class EventBulletDamage
    {
        public CCSPlayerController Attacker { get; set; }
    }

    public class EventRoundEnd { }
    public class EventRoundStart { }

    public class Listeners
    {
        public delegate void OnMapStart(string mapName);
        public delegate void OnTick();
        public delegate void OnServerPrecacheResources(Modules.Utils.ResourceManifest manifest);
        public delegate void OnPlayerChat(CCSPlayerController player, string message, bool teamChat);
    }

    public abstract class BasePlugin
    {
        // 真实 API 里 GameEventHandler<T> 是 BasePlugin 的嵌套委托
        public delegate HookResult GameEventHandler<T>(T @event, GameEventInfo info);

        public abstract string ModuleName { get; }
        public abstract string ModuleVersion { get; }
        public abstract string ModuleAuthor { get; }
        public abstract string ModuleDescription { get; }
        public virtual string ModuleDirectory => AppContext.BaseDirectory;
        public virtual void Load(bool hotReload) { }
        public virtual void Unload(bool hotReload) { }
        public void RegisterListener<T>(T handler) where T : Delegate { }
        public void RemoveListener<T>(T handler) where T : Delegate { }
        // 真实 API 1.0.381.0：RegisterEventHandler<T>(GameEventHandler<T>, HookMode) -> void
        // 签名字节 30 01 02 01 15 12 a1 3c 01 1e 00 11 83 04 解码：
        //   GENERIC/HASTHIS, GenParamCount=1, ParamCount=2, Ret=VOID(01),
        //   param1=GameEventHandler`1<!!0>, param2=HookMode
        // GameEventHandler<T> 是 BasePlugin 的嵌套委托（上面已声明）
        public void RegisterEventHandler<T>(GameEventHandler<T> handler, HookMode mode) { }
        public void DeregisterEventHandler<T>(GameEventHandler<T> handler, HookMode mode) { }

        // 真实 API：void AddCommand(string name, string description, CommandInfo.CommandCallback handler)
        // 签名 blob = 20 03 01 0e 0e 12 a0 ec
        //   HASTHIS, 参数数=3, 返回=VOID, (string, string, CommandInfo.CommandCallback)
        // 注册后玩家在聊天输入 !name / .name、控制台用 css_name 都能触发。
        public void AddCommand(string name, string description, Modules.Commands.CommandInfo.CommandCallback handler) { }
        public Modules.Timers.Timer AddTimer(float interval, Action callback, Modules.Timers.TimerFlags? flags = null)
            => new Modules.Timers.Timer(interval, callback, flags);
    }
}
