# KA 点歌姬

在 B 站直播间发 `点歌 歌名`，点歌姬负责排队，KA Music 负责播放。支持点歌反馈、直播挂件、礼物规则和场次统计。

> **必须给 KA Music 源码打补丁。直接安装的原版 KA 不能接收点歌。**
> 这是非官方项目，基于 [Linsxyx 的 KA Music 5.2.11](https://github.com/Linsxyx/KugouMusic.NET/tree/ec67943fe02da440422eeed5a34842a659a4bb72)。脚本下载指定版本的源码，在副本上打补丁，生成独立的播放器。**不用卸载原版，也不要把补丁放进原版安装目录。**

## 安装（Windows 10/11，64 位）

1. 安装 [Git for Windows](https://git-scm.com/download/win) 和 [.NET 10 SDK x64](https://dotnet.microsoft.com/download/dotnet/10.0)（选 **SDK**，不是只装运行时）。关闭安装窗口后再进行下一步。
2. 从 [发布页](https://github.com/print636/KA-Music-Bili-SongRequest/releases/latest) 下载源码包，**全部解压**到一个短路径，例如 `D:\KA`。
3. 双击 `build.cmd`。保持联网，等它下载、校验源码、打补丁、编译并自检。看到 **Done** 就装好了。只需做一次。
4. 打开生成的 `dist` 文件夹。里面有两个程序，请保留这两个文件夹的相对位置。

| 先后 | 打开哪个 | 做什么 |
| --- | --- | --- |
| 1 | `KA\KugouAvaloniaPlayer.exe` | 补丁版 KA。登录后选「列表循环」，先放一首歌。 |
| 2 | `App\KA点歌姬.exe` | 点「测试搜歌」。看到歌名和歌手就连上了，这一步不会加歌。 |

**运行前先从托盘退出原版 KA 和旧版点歌姬。** 只点右上角的 × 可能只是隐藏。两个 KA 共用单实例和用户资料，第一次换版本前建议在退出后备份 `%APPDATA%\kugou`、`%LOCALAPPDATA%\kugou` 和 `%LOCALAPPDATA%\KADeskSong`。

## 开播

把补丁版 KA 最小化到任务栏，或按 KA 设置收进托盘。点歌姬里填房间号或直播间链接，点「连接弹幕」。观众发 `点歌 歌名` 即可，不用写歌手。不要开单曲循环、随机播放或私人 FM。

搜歌和设置下一首通过本机通信完成，不操作搜索框、不模拟点击，也不会为了点歌还原 KA。若没连上补丁版，会提示检查连接，不会改用窗口操作。

- [点歌、撤回、指定歌手、挂件和礼物规则](docs/usage.md)
- [补丁怎么用、改了什么、如何手动编译和验证](docs/patch.md)

## 常见问题

- **提示打开补丁版？** 从托盘退出所有 KA，只启动本项目生成的 `dist\KA\KugouAvaloniaPlayer.exe`。两个程序用同一 Windows 用户运行，都不需要管理员权限。
- **点歌姬打不开或白屏？** 安装 [WebView2 运行时](https://developer.microsoft.com/microsoft-edge/webview2/)。换电脑使用还要安装 .NET 10 桌面运行时 x64。
- **编译失败？** 检查 Git、.NET 10 SDK 和 GitHub、NuGet 的网络连接。若提示校验失败，先确认来源，再移走 `work\KA.zip` 重试，不要跳过校验。已有 `dist` 时脚本会停下，请先把旧目录改名备份。
- **点歌成功但没播？** 成功表示已排进点歌姬。每次只把队首送到 KA，以免后点的歌插队。能搜到不代表有播放权限；请用同一账号在 KA 检查。看「历史」里的原因再决定是否继续排歌。
- **怎样换回原版？** 退出两个程序，重新打开原版 KA。原版安装文件没有被覆盖。需要旧版点歌姬时请搭配原版 KA 使用。回退程序不会自动撤销已经发生的播放或存档变化。

## 许可

点歌姬和补丁采用 [MIT](LICENSE)。[KA Music 原作者及许可](UPSTREAM-LICENSE.txt) 保留。仓库不提供 KA 成品、账号、音乐或会员权限。WebView2 许可见 [THIRD_PARTY](THIRD_PARTY/)。如自行分发构建产物，请另外核对播放器所用音频组件等第三方许可。
