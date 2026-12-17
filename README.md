# ZePanel

**在 Windows 上管理 CS2 僵尸逃跑（Zombie Escape）练习服，或直接测试还没发到创意工坊的 Hammer 地图。**

ZePanel 是 [ZePractice](https://github.com/CyberMot-233/ZePractice) 的本机桌面面板。它控制已有的专服，读取本机日志和配置，不附带 CS2 游戏文件、插件二进制、玩家资料或地图。

[快速开始](#快速开始) · [本地单人测图](#本地单人测图) · [管理员权限](#管理员权限) · [日志与恢复](#日志与恢复) · [开发与测试](#开发与测试)

![ZePanel 服务器概览，显示启动地图、人数、资源和开服操作](docs/overview.png)

> 截图由实际 WPF 界面使用演示配置生成。版本号、服名、地图、容量和编译时间均为示例。

## 快速开始

需要 **Windows x64**、Windows PowerShell 5.1 和 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。只运行已构建的程序时，需要 x64 版 .NET 10 Desktop Runtime。面板使用 WPF，不是网页服务。

1. 先按 ZePractice 的说明部署独立的 CS2 专服、Metamod:Source、[CS2Fixes](https://github.com/Source2ZE/CS2Fixes)、CounterStrikeSharp 和 ZePractice。确认原启动脚本可用，且 `server-settings.json` 中的 `GameRoot`、`DiagnosticsRoot`、端口与本机 RCON 已配置。专服目录应与 Steam 客户端分开。
2. 在 PowerShell 里获取并构建面板：

   ```powershell
   gh repo clone CyberMot-233/ZePanel
   cd ZePanel
   dotnet publish .\source\ZePanel.csproj -c Release -r win-x64 --self-contained false -o .\app
   ```

3. **停服后**安装兼容启动脚本。把下面的示例路径换成包含 `server-settings.json` 和 `tools` 的 ZePractice 目录，不能指向 `game`：

   ```powershell
   $server = 'D:\cs2server\ZePractice'
   powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\compat\Install-Launcher.ps1 -ServerHome $server -WhatIf
   powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\compat\Install-Launcher.ps1 -ServerHome $server
   ```

   安装器只替换已识别的 [ZePractice 原版启动脚本](https://github.com/CyberMot-233/ZePractice/blob/04b35c57fb71a3f18e096581a7a947ea48ae12e6/tools/Start-ZePractice.ps1)，先在原目录保留 `.bak`。已经安装则跳过。自定义或不同版本不会被覆盖，请对照 [兼容脚本](compat/Start-ZePractice.ps1) 手动合并 `MaxPlayers`、`SoloAddon`、`SoloProject` 与运行记录字段。保留 ZePractice 原有的其他工具脚本。
4. 双击 `启动面板.bat` 或 `app\ZePanel.exe`。移动程序时保留整个 `app` 目录。面板默认查找与 `ZePanel` 同级的 `ZePractice`，首次找不到时进入 **工具设置**。可以直接粘贴路径，也可以双击进入子文件夹。
5. 在 **服务器设置** 中保存开服参数，回到 **服务器概览 → 启动服务器**。等待加载完成后，复制连接命令到 CS2 客户端控制台。关闭面板不会自动停服；要结束专服，请使用 **停止**。

<details>
<summary>服务器设置与启动方式</summary>

![服务器名称、人数上限、端口、地图及回合设置](docs/settings.png)

| 项目 | 说明 |
| --- | --- |
| 人数与网络 | 1 至 64 人，旧配置默认 64 人；端口 1024 至 65535。仅本机使用时绑定 `127.0.0.1`。 |
| 创意工坊 | 同时填写地图名与数字工坊 ID。启动过程中可能短暂显示 `de_dust2`，等待专服切换到目标地图。 |
| 普通本地图 | 工坊 ID 留空。地图应已安装在专服可读取的位置。开发中的项目使用下方的单人测图入口。 |
| 游戏规则 | 设置地图时长、回合上限、单回合时长、机器人、局域网模式和自动连跳。停服后保存，下次开服生效。 |

</details>

## 本地单人测图

![本地测图：按项目和地图名列出编译状态、VPK 大小和时间](docs/maps.png)

**无需工坊 ID，也不会上传地图。** 在 Hammer 中完成编译，再在 **工具设置** 指定客户端的两个根目录。不要直接选某张图或某个项目的 `maps` 子目录。

| 路径 | 以 `coast` 项目为例 |
| --- | --- |
| 源目录 `…\content\csgo_addons` | `coast\maps\ze_lighthouse.vmap` |
| 编译目录 `…\game\csgo_addons` | `coast\maps\ze_lighthouse.vpk` |

1. 停止当前专服，打开 **本地测图 → 刷新地图**，搜索项目或地图名。
2. 选择已编译的地图并点 **单人启动**。源文件更新时会提示确认；包头异常时需重新编译。项目名和地图名支持英文字母、数字、下划线和连字符。
3. 等待地图加载，在概览复制连接命令，例如 `connect 127.0.0.1:27015`，在本机 CS2 客户端控制台执行。若服务端口不同，以面板为准。
4. **重启** 会保留单人模式并重新暂存当前地图。要切回普通开服，请先 **停止**，等待恢复完成，再点 **启动服务器**。

单人模式使用当前选择的专服，临时限制为 `127.0.0.1`、`sv_lan 1`、1 人、0 个机器人。程序将编译资源暂存到专服的 `game\csgo_addons\zepanel_<会话标识>`，校验 VPK 后在 `game\csgo\maps` 创建临时硬链接，并在正常退出后还原同名地图。客户端和服务器可以在不同盘；专服上的暂存目录和目标地图目录必须支持同卷硬链接。诊断日志目录也需与专服处于可建立硬链接的同一卷。

## 管理员权限

在 **管理员权限** 用 17 位个人 SteamID64 添加账号，按名称、ID 或等级搜索。已有账号的 ID 只读。切换等级会更新默认豁免值，可在保存前调整。

| 等级 | ZePractice 角色 | CS2Fixes 标记 | 默认豁免 |
| --- | --- | --- | ---: |
| 协管 | `moderator` | `bcfj` | 10 |
| 管理员 | `admin` | `bcdefgjk` | 50 |
| 超级管理员 | `admin` | `z`，CSS 对应 `@css/root` | 90 |

保存时同步写入 CounterStrikeSharp、CS2Fixes 和 ZePractice。在线时请求三套插件重载并核对响应；离线时下次启动生效。服主、自定义组和额外命令覆盖受保护。如果显示“已写入磁盘，但在线重载未确认”，请检查实时日志，修复后点 **重新加载**，不要重复添加同一个 ID。

## 日志与恢复

- **实时日志** 合并控制台、插件和启动脚本输出，保留最近 12,000 行。关闭自动滚动后仍接收新行，重新开启会跳到末尾。清空视图不删除源日志。导出结果位于 `app\data\exports`。
- **备份** 位于 `app\data\backups`，按操作和时间分目录。配置被其他程序修改时，请先刷新再编辑。恢复前停服，核对备份中的文件名和原目录，再还原对应版本。
- **异常断电或强制结束启动脚本** 可能留下临时文件。先确认对应专服和启动脚本都已退出。若发现 `地图名.vpk.zepanel_<标识>.bak`，先另外备份并移开同名临时 VPK，再将 `.bak` 恢复为原地图名。核对会话标识后再清理对应的临时 addon 和 CFG。
- **隐私**：`server-settings.json`、RCON 配置、管理员名单、日志、备份和地图均由 `.gitignore` 排除。日志会遮盖常见敏感字段，但可能仍含玩家信息或本机路径，分享前请人工检查。

## 开发与测试

```powershell
dotnet run --project .\tests\ZePanel.Checks.csproj -c Release
```

测试使用临时目录、合成账号和模拟文件，在 Windows 桌面环境检查配置冲突、权限写入、地图配对、日志增量读取、自动滚动和六个页面的布局。不启动 CS2，不依赖现有服务器。真实地图加载、玩家连接及插件兼容性仍需在对应版本的专服上验证。

| 目录 | 内容 |
| --- | --- |
| [`source/`](source/) | WPF 源码、面板启动脚本、图标和字体 |
| [`compat/`](compat/) | ZePractice 兼容启动脚本和安装器 |
| [`tests/`](tests/) | 离线检查与 WPF 界面验证 |
| [`docs/`](docs/) | 使用演示数据生成的界面截图 |

权限解析器来自 [ZePractice](https://github.com/CyberMot-233/ZePractice)。图标字体来自 Lucide Static 0.468.0，许可见 [Lucide-LICENSE.txt](source/Assets/Lucide-LICENSE.txt)。
