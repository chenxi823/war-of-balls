# 星潮 · StarTide

使用压缩包时，先完整解压，再双击 `StarTide.exe`。保留可执行文件旁的文件夹和 DLL。项目内的可执行文件位于 `Builds/StarTide/StarTide.exe`。

## 开始游戏

首次启动默认使用无边框全屏。按 `F11` 或点击主菜单右上角的显示模式按钮，可以切换全屏和可调整大小的窗口。游戏会记住显示模式、音量、静音和开局速度。

- **开始游戏**　选择红、绿、蓝、黄中的一方。把鼠标移到右侧战场瞄准，点击敌方炮台锁定目标，右键解除。没有锁定目标时，将鼠标移出战场即可恢复自动扫射。你的炮台被淘汰后可以继续观战。
- **自动观战**　四方全程自动对战，适合观看或录制。
- **玩法说明** 和 **游戏设置** 也能在暂停菜单中打开。使用方向键选择，回车确认，Esc 返回。

## 对战规则

左侧弹珠落入倍率槽后，数值翻倍或乘以 4、8，再从回流管重新发射。穿过中间气流的弹珠会在底部传送带上触发风暴、机枪、护盾、大球或狙击。右侧同色炮台显示剩余护盾和弹药。

最后存活的队伍获胜。若达到对局时限，系统会综合基地状态、领土和技能等数据判胜。战后依次展示名次、各队雷达图和技能统计，每页停留 8 秒，循环播放。用左右方向键或点下方的页签切换战报。点击「再来一局」可用当前阵营和新种子继续游戏。

将鼠标移至画面底部可唤出控制栏。若点过「隐藏」，按 `H` 恢复。启动时加上 `-hideHud` 可直接进入无控制栏的观战画面。

| 按键 | 操作 |
| --- | --- |
| 空格 | 暂停或继续 |
| 1 / 2 / 3 / 4 | 切到 0.5 / 1 / 2 / 4 倍速 |
| - / + | 降低或提高一档速度 |
| R | 用相同种子重开 |
| N | 换随机种子开新局 |
| H | 隐藏或恢复控制栏 |
| F11 | 切换窗口和全屏 |
| M | 静音或恢复声音 |
| Esc | 暂停菜单或返回上一级 |

## 构建和验证

用 Unity 6000.5.7f1 打开项目，从 `StarTide → Build Windows` 构建。菜单中的 `Physics Check` 检查弹珠边界和技能触发，`Fluid Check` 检查流体渲染，`Tournament` 模拟种子 1 到 20 并写入 `Captures/tournament.csv`。

普通启动会进入主菜单。`-spectate`、`-seed`、`-speed`、`-seek` 或 `-hideHud` 可跳过菜单直接观战。在项目根目录用 PowerShell 运行以下命令，可从种子 17 的第 60 秒开始观战。

```powershell
.\Builds\StarTide\StarTide.exe -seed 17 -seek 60 -speed 2
```

`-seek` 的单位是对局秒。快进会计算此前的弹珠和战斗过程，只重算最后 20 秒的流体，因此画面细节会与从头播放略有不同。

以下命令会在实际游戏窗口中检查画面和控制功能，并将截图保存至当前目录的 `Captures`。运行时保持窗口可见，隐藏或最小化可能使画面停止重绘。检查失败时进程返回非零退出码。

```powershell
.\Builds\StarTide\StarTide.exe -screen-fullscreen 0 -seed 17 -tideQA -probe -shots '1,2,8' -testFor 10 -qaTag smoke -logFile smoke.log | Out-Null
$LASTEXITCODE
```

验证主菜单、原生全屏和窗口切换、炮台锁定、暂停和返回主菜单时，运行以下命令。

```powershell
.\Builds\StarTide\StarTide.exe -tideQA -menuProbe -shots '1,3,5,7,9,11,13,17' -testFor 18 -qaTag menu -logFile menu.log | Out-Null
$LASTEXITCODE
```
