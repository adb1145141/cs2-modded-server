Fixed the music playback issue.

### What changed

- **SniperSpotlight v1.4.6**
- AWP / SSG08 hit and miss music no longer overlap: switching from a hit to a miss stops the previous track before the new one starts.
- The StopSound usermessage is now resolved after the plugin finishes loading, with a full-table fallback scan and an on-disk message id cache, so sound stopping works from the first round onward.
- Failed probes are retried with backoff instead of being silently skipped.

### Package contents

Full server modding package (Metamod, CounterStrikeSharp and plugins, MultiAddonManager, configs, sniper spotlight assets). CS2 game files are **not** included — run `win.bat` with your existing server install, and fill in `win.ini` first.

Images are served by the plugin's built-in HTTP server on port `8765`; music comes from the Steam Workshop sound addon `3854833123`.

### 中文摘要

修复了播放问题：狙到后转为空枪时，会先停止上一首音乐再播放新的音乐，不再叠加。音效停止通道改为插件加载完成后再探测，扫描全表兜底并缓存消息 ID。

**Full Changelog**: https://github.com/adb1145141/cs2-modded-server/commits/CS2-modserver-R261213
