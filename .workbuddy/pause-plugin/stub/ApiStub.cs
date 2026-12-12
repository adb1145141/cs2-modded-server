using System;

namespace CounterStrikeSharp.API
{
    public static class Server
    {
        public static void ExecuteCommand(string command) { }
        public static void PrintToChatAll(string message) { }
    }
}

namespace CounterStrikeSharp.API.Core
{
    public class CCSPlayerController
    {
        public bool IsValid { get; }
        public bool IsBot { get; }
        public int Slot { get; }
        public string PlayerName { get; set; }
        public void PrintToChat(string message) { }
    }

    public class Listeners
    {
        public delegate void OnPlayerChat(CCSPlayerController player, string message, bool teamChat);
        public delegate void OnMapStart(string mapName);
    }

    public abstract class BasePlugin
    {
        public abstract string ModuleName { get; }
        public abstract string ModuleVersion { get; }
        public abstract string ModuleAuthor { get; }
        public abstract string ModuleDescription { get; }

        public virtual void Load(bool hotReload) { }
        public virtual void Unload(bool hotReload) { }
        public void RegisterListener<T>(T handler) where T : Delegate { }
    }
}

namespace CounterStrikeSharp.API.Modules.Utils
{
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
