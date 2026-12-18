删除了 SniperSpotlight，现在迁移到根目录下面的 SniperSpotlight-已停用 文件夹；matchpause 插件添加了《Cool & Powerful》暂停音乐，可使用 !noisy 来提前停止，大写 !NOISY 永久停用。

### 更新内容

- **移除 SniperSpotlight**
  - 三处部署目录中的 `SniperSpotlight` 插件文件已全部删除，`win.bat` 重启不会回装。
  - 原 `.workbuddy/sniper-plugin` 源码、三处部署副本、工坊音效与发布教程完整迁移到根目录 `SniperSpotlight-已停用/` 文件夹归档。
- **MatchPause v1.1.9：暂停音乐《Cool & Powerful》**
  - `.p` 请求暂停后，在下一回合冻结时间显示暂停时开始播放；`.un` 解除暂停后，保持播放到冻结结束、回合正式开始才停止。
  - 暂停音乐对所有真人玩家播放，曲长 103 秒循环。
  - 暂停音乐播放时输入 `!noisy`（或 `!pmstop`）：只停止发送者自己的音乐，本次暂停期间不再播放，下一次暂停恢复。
  - 输入大写 `!NOISY`：只对发送者永久停用暂停音乐，跨回合、换图保持，再输入一次 `!NOISY` 恢复。
- 同步 BotController、InventorySimulator 等插件文件更新。

### 包内容

完整服务器整合包（Metamod、CounterStrikeSharp 与插件、配置、暂停音乐音效等），**不包含** CS2 游戏本体。使用现有服务器安装运行 `win.bat` 即可，首次使用先填写 `win.ini`。

暂停音乐音效通过 Steam 创意工坊音效包 `3854833123` 提供。

**Full Changelog**: https://github.com/adb1145141/cs2-modded-server/commits/CS2-modserver-R261219
