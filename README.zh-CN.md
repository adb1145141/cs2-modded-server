# CS2 模组专用服务器（Windows · 150 人）

基于 [kus/cs2-modded-server](https://github.com/kus/cs2-modded-server) 二次定制的
Counter-Strike 2 专用服务器，针对 Windows 主机重新调校：**150 人上限、128 tick、
机器人为主的混战、带暂停音乐的比赛暂停、饰品模拟**。

本文档只描述本仓库这一版。上游 README 未收录——运行、配置、扩展所需的内容都在下面。

> English: [README.md](README.md)

---

## 主要特性

| 特性 | 说明 |
| --- | --- |
| 150 人 | `MAXPLAYERS=150`、`mp_limitteams 150`、`mp_autoteambalance 0`，两边都能塞满机器人 |
| 机器人增强套件 | 更准的枪法、买枪逻辑、投掷物、随机饰品，以及控制 / 隐藏 / 视野三层 |
| ~~狙击击杀特效~~ | ~~AWP / SSG08 击杀叠加图片并播放音乐，仅自己可见；开火未命中切换到“空枪”素材~~ |
| 比赛暂停 | 聊天 `.p` / `.un` 暂停与恢复；《Cool & Powerful》暂停音乐，支持 `!noisy` / `!NOISY` |
| 饰品模拟 | `!ws` 式武器 / 刀 / 手套 / 探员 / 音乐盒切换 |
| 工坊音效包 | 由 MultiAddonManager 自动下发给客户端 |

---

## 快速开始

1. 只需要 Windows 和 PowerShell —— 首次运行 `win.bat` 会自动下载 SteamCMD。
2. 编辑 `win.ini`：

```ini
IP=0.0.0.0            ; 公网 IP，0.0.0.0 为自动
MAXPLAYERS=150        ; 本版硬上限
PORT=27015
TICKRATE=128
API_KEY=              ; Steam Web API Key，玩工坊地图需要
STEAM_ACCOUNT=        ; GSLT，https://steamcommunity.com/dev/managegameservers
LAN=1                 ; 0 = 公网，1 = 仅局域网
SERVER_PASSWORD=
RCON_PASSWORD=
EXEC=on_boot.cfg
```

3. 双击 `win.bat`，它会依次：
   - 下载 / 更新 CS2 专用服务器（`app_update 730`）到 `server\`
   - 给 `server\game\csgo\gameinfo.gi` 打补丁以加载 Metamod
   - **删除** `server\game\csgo\addons\` 与 `server\game\csgo\cfg\settings\`
   - 复制 `game\csgo\*` → `server\game\csgo\`
   - 复制 `game\csgo\addons\windows\*` → `server\game\csgo\`（Windows 专用 DLL / `.vdf`）
   - 复制 `custom_files\*` → `server\game\csgo\`（你的覆盖最后生效）
   - 启动 `cs2.exe -dedicated -maxplayers 150 -tickrate 128 ... +exec on_boot.cfg`

> 约 70 GB 的游戏本体（`server\`）**不在**本仓库内，由 SteamCMD 重新生成。
> 仓库只保存模组源文件、配置与插件源码。

---

## 版本发布

发布 tag 的命名规则固定为 `CS2-modserver-<渠道><年月日>`。

| 部分 | 含义 |
| --- | --- |
| `CS2-modserver-` | 固定前缀 |
| `R` | 正式版（Release） |
| `B` | 测试版（Beta） |
| `YYMMDD` | 打包日期 |

例如 `CS2-modserver-R261213` 就是 2026-12-13 的正式版。

每个 release 都附带 `CS2-modserver-<tag>.zip`：完整的整合包（配置、插件、Metamod、
CounterStrikeSharp、暂停音乐素材、归档的狙击素材），不含 CS2 游戏本体。GitHub 自动生成的
`Source code (zip)` / `Source code (tar.gz)` 只有仓库源码、没有已编译的 addons，
想直接开服用 release 附件。

---

## 仓库结构

```
win.bat / win.ini        启动器与配置
game\csgo\               模组源目录（addons、cfg、地图组），启动时复制到 server\
game\csgo\addons\windows Windows 专用覆盖（DLL、.vdf），后合并
custom_files\            你的自定义内容，最后复制，永远覆盖
  cfg\multiaddonmanager\ 下发给客户端的工坊附加包 ID
  addons\counterstrikesharp\plugins\ 已安装的 CS# 插件与配置
SniperSpotlight-已停用\      已停用狙击特效插件的源码、文档与工坊素材归档
.workbuddy\pause-plugin\   自写暂停插件源码
.workbuddy\memory\         开发笔记（环境坑、调试记录）
server\                  由 SteamCMD 生成，不提交
```

三条规则：

- `custom_files\` 下的内容会在启动时覆盖 `game\csgo\`，个人修改都放这里。
- `server\game\csgo\addons\` 每次启动都会被清空，**不要**直接改 `server\` 里的文件。
- 插件自己写在 DLL 旁边的配置文件，必须镜像到
  `custom_files\addons\counterstrikesharp\plugins\<插件名>\`，否则重启就丢。

---

## 玩家聊天指令

在游戏内聊天栏输入；标明的 `!` 与 `.` 前缀都可用。

| 指令 | 作用 |
| --- | --- |
| `.p` | 请求暂停比赛（`mp_pause_match`，下一次冻结时间生效，2 秒冷却） |
| `.un` | 取消暂停（`mp_unpause_match`） |
| ~~`!snipnb`~~ | ~~预览Danking特效 图片 + 音乐（仅自己可见）~~ |
| ~~`!snipsb`~~ | ~~预览Jee特效：图片 + 音乐（仅自己可见）~~ |
| `!noisy` / `!pmstop` | 只对发送者静音暂停音乐：本次暂停期间不再播放 |
| `!NOISY` | 只对发送者永久停用 / 恢复暂停音乐（全大写） |
| `!rtv` | 发起换图投票（上游 MatchZy） |(未测试)
| `!gamemode` | 发起换模式投票（上游 MatchZy） |(未测试)

---

## 服务器控制台 / RCON 指令

多条命令可用 `;` 连成一行。RCON 需要在 `win.ini` 里设置 `rcon_password`，
用聊天 `!rcon` 或外部 RCON 工具连接。

### 一人成军（自己一方 120 个 bot，CT）

```
bot_kick; bot_quota 120; bot_quota_mode normal; bot_join_team CT; bot_join_after_player 0; mp_limitteams 0; mp_autoteambalance 0; mp_restartgame 1
bot_kick; bot_quota 3; bot_quota_mode normal; bot_join_team T; bot_join_after_player 0; mp_limitteams 0; mp_autoteambalance 0; mp_restartgame 1
```

### 一人成军（换边后：CT 3 个 bot，T 63 个 bot）

```
bot_kick; bot_quota 3; bot_quota_mode normal; bot_join_team CT; bot_join_after_player 0; mp_limitteams 0; mp_autoteambalance 0;
bot_kick; bot_quota 63; bot_quota_mode normal; bot_join_team T; bot_join_after_player 0; mp_limitteams 0; mp_autoteambalance 0;
```

### 连跳

```
sv_enablebunnyhopping 1; sv_autobunnyhopping 1; sv_airaccelerate 9999; sv_maxvelocity 9999
```

### 创意工坊地图

```
host_workshop_map <工坊地图 ID>
```

### 其他常用

| 指令 | 作用 |
| --- | --- |
| `mp_pause_match` | 暂停比赛（等同 `.p`） |
| `mp_unpause_match` | 恢复比赛（等同 `.un`） |
| `sv_alltalk 1` | 开启全员语音（双方都能听见） |
| `mp_warmup_end` | 立即结束热身 |

---

## ~~狙击特效插件 SniperSpotlight~~

> 已停用——三处部署目录中的插件文件已删除，源码、文档与工坊素材归档在仓库根目录 `SniperSpotlight-已停用\`。

~~源码：`.workbuddy\sniper-plugin\`，部署到
`custom_files\addons\counterstrikesharp\plugins\SniperSpotlight\`。~~

~~**规则**~~

- ~~用 **AWP / SSG08** 击杀 → 保留原击杀卡牌，叠加 Danking 图片并播放 音乐，仅射手本人可见可听。~~
- ~~开火但**未命中任何人** → 判定空枪，切 Jee 图片 + 音乐。~~
- ~~狙到与空枪互斥：播放新曲前会先停掉旧曲，不会两首叠放。~~
- ~~一首播完后再触发，会从头重新播放。~~
- ~~回合结束不会立刻清图，图片会多留 `CelebrationGraceSeconds`（8 秒），
  这样“最后一杀”也能看见。~~
- ~~`!noisy` 立即停止当前曲并清掉图片。~~

~~**素材如何到达客户端**~~

| ~~素材~~ | ~~机制~~ |
| --- | --- |
| ~~图片（`nb.png`、`sb.png`）~~ | ~~插件内置 HTTP 服务（`TcpListener`，默认端口 **8765**）从插件目录直接发 PNG，URL 带 `?v=<ticks>` 版本号穿透客户端缓存。客户端直连，外网玩家需要能访问这个端口~~ |
| ~~音乐~~ | ~~工坊附加包 **3854833123** 里的 `soundevents_addon.vsndevts`，由 MultiAddonManager 通过 `mm_extra_addons` / `mm_client_extra_addons` 下发给所有客户端。播放用 `EmitSound`，停止用 `CMsgSosStopSoundEvent`（usermessage 209，字段 `soundevent_guid`）~~ |

~~**配置**（插件目录下 `config.json`，重启不丢）：~~

| ~~键~~ | ~~含义~~ |
| --- | --- |
| ~~`ImageHttpPort` / `ImageHttpHost`~~ | ~~内置图片服务端口 / 对外广播的主机名（留空自动探测本机 IP）~~ |
| ~~`ImageWidth`、`ImageHeight`~~ | ~~中央 HTML 里的渲染尺寸（高度 `0` 表示按比例）~~ |
| ~~`ImageRefreshTicks`~~ | ~~重发间隔——CS2 大约每秒重置一次中央 HTML，所以必须持续重发~~ |
| ~~`CelebrationGraceSeconds`~~ | ~~回合结束后图片继续保留的秒数~~ |
| ~~`SuccessSoundEvent` / `MissSoundEvent`~~ | ~~工坊包里的音效事件名~~ |
| ~~`SuccessSoundCommand` / `MissSoundCommand`~~ | ~~`EmitSound` 解析不到事件时的 `play` 兜底命令~~ |
| ~~`SuccessMusicSeconds` / `MissMusicSeconds`~~ | ~~曲长，用于判断“是否已播完”~~ |
| ~~`ReplayAfterMusicEnds`~~ | ~~播完后再触发是否从头重播~~ |
| ~~`PreviewSeconds`~~ | ~~`!snipnb` / `!snipsb` 预览时长~~ |

---

## 暂停插件 MatchPause

源码：`.workbuddy\pause-plugin\`（v1.1.9）。

- `.p` —— 请求暂停，实际执行 `mp_pause_match`（下一次冻结时间生效）；
  每人 2 秒冷却，换图后状态重置。
- `.un` —— 执行 `mp_unpause_match`。
- **暂停音乐** ——《Cool & Powerful》（工坊音效包 `3854833123`，103 秒循环）：
  暂停在下一回合冻结时间显示暂停时对所有真人玩家播放；`.un` 后保持播放直到冻结结束、
  回合正式开始才停止。
- `!noisy` / `!pmstop` —— 只停止发送者自己的暂停音乐，本次暂停期间不再播放（循环重播也跳过），
  下一次暂停恢复。
- `!NOISY` —— 只对发送者永久停用 / 恢复暂停音乐，跨回合、跨图保持。

---

## 已装插件

### 框架

| 组件 | 版本 | 作用 |
| --- | --- | --- |
| [Metamod:Source](https://github.com/alliedmodders/metamod-source) | 2.0.0-dev | Source 引擎插件加载器 |
| [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp) | 1.0.381（.NET 10） | C# 插件运行时 |
| [MultiAddonManager](https://github.com/Source2ZE/MultiAddonManager) | — | 向客户端下发工坊附加包（音效包） |
| [MovementUnlocker](https://github.com/Source2ZE/MovementUnlocker) | — | 解除地面速度上限（CS:S 手感） |
| [ServerListPlayersFix](https://github.com/Source2ZE/ServerListPlayersFix) | — | 修复服务器浏览器的在线人数显示 |

### 机器人

| 插件 | 上游 | 作用 |
| --- | --- | --- |
| BotAI / BotAimImprover / BotBuy / BotState / NadeSystem / RoundDamageRecap / BotRandomizer | [ed0ard/CS2-Bot-Improver](https://github.com/ed0ard/CS2-Bot-Improver) | 枪法、经济、投掷物、局势判断、饰品随机 |
| BotController + BotControllerImpl | [XBribo/CS2-Bot-Controller](https://github.com/XBribo/CS2-Bot-Controller) | 原生 Bot 控制层 |
| BotHider + BotHiderImpl | [XBribo/CS2-Bot-Hider](https://github.com/XBribo/CS2-Bot-Hider) | 从玩家列表 / 观战视角隐藏 Bot |
| BotVision | [XBribo/CS2-Bot-Vision](https://github.com/XBribo/CS2-Bot-Vision) | Bot 视野与索敌 |
| CS2-Smarter-Bot | [ed0ard/CS2-Smarter-Bot](https://github.com/ed0ard/CS2-Smarter-Bot) | `BotState` 背后的行为策略 |

### 管理与其他

| 插件 | 上游 | 作用 |
| --- | --- | --- |
| AdminPlus | [debr1sj/CS2-AdminPlus](https://github.com/debr1sj/CS2-AdminPlus) | 管理员菜单、封禁 / 踢人、投票、聊天管控 |
| InventorySimulator | [ianlucas/cs2-css-inventory-simulator](https://github.com/ianlucas/cs2-css-inventory-simulator) | 武器 / 刀 / 手套 / 探员 / 音乐盒模拟（`!ws`） |
| MaxTeamPlayersOverride | [Kandru/cs2-max-team-players-override](https://github.com/Kandru/cs2-max-team-players-override) | 突破每队人数上限 |
| MatchPause | 本仓库 `.workbuddy\pause-plugin\` | `.p` / `.un` + 暂停音乐（`!noisy` / `!NOISY`） |
| ~~SniperSpotlight~~ | ~~本仓库 `.workbuddy\sniper-plugin\`~~ | ~~狙击击杀 / 空枪特效~~（已移除，归档在 `SniperSpotlight-已停用\`） |

第三方插件版权归各自作者所有。

---

## 已知限制

- **CS2 没有 FastDL。** 客户端无法从服务器下载任意文件，所以音乐必须做成工坊附加包；
  图片只能走 HTTP。
- **没有可用的“停止音效”控制台命令。** `stopsound` 在客户端受 FCVAR 限制，服务端注入会被拒。
  停止只能靠 `EmitSound` 返回的 `soundevent_guid` 配合 `CMsgSosStopSoundEvent`。
- **音乐无法跨回合延续。** 回合切换时引擎会掐断 `csgo_music` 通道，且没有 seek / resume 接口，
  任何“接着播”的做法实际上都是从 0 秒重来，所以本版干脆不做。
- ~~**图片只能居中。** `PrintToCenterHtml` 渲染的是固定布局 HTML，绝对定位无效，
  没法把图片钉在击杀卡牌上方。~~
- ~~**图片端口必须可达。** 外网玩家需要能访问 `http://<服务器IP>:8765/`。~~
- ~~机器人不会触发狙击特效（插件只跟踪真人玩家）。~~

---

## 致谢与许可

基于 [kus/cs2-modded-server](https://github.com/kus/cs2-modded-server)，许可见 `LICENSE`。
第三方插件版权归各自作者；自写的 `MatchPause` 与 `SniperSpotlight` 属于本仓库。
