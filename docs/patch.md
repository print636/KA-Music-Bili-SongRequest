# KA 源码补丁

[回到安装步骤](../README.md) · [下载上游源码](https://codeload.github.com/Linsxyx/KugouMusic.NET/zip/ec67943fe02da440422eeed5a34842a659a4bb72) · [查看补丁](../patches/KA-Music-5.2.11.patch)

## 自动安装

日常使用只需运行 `build.cmd`。它把上游压缩包放进 `work\KA.zip`，在新的 `work\job-...\KA-src` 下解压并应用补丁。自检通过才会生成 `dist`。脚本不修改已安装的 KA，不会打开任何播放器，也不需要输入账号。

下载很慢时，可以用上面的链接手动下载，把压缩包原样保存为 `work\KA.zip` 后重试。只适用于 KA 5.2.11 的这个提交：

- Commit：`ec67943fe02da440422eeed5a34842a659a4bb72`
- 上游 ZIP 的 SHA256：`B659B30D6B632E883F6C430FB77868EF9F9DF3B77F2E54967E28356640A2C821`

不能把补丁贴到 exe 上。上游发布新版后，也不要直接修改脚本中的版本号。应先核对源码变动，再重新生成补丁。

## 手动打补丁（开发者）

在项目根目录打开 PowerShell。以下示例使用全新目录，已运行过自动安装的用户不用重复做。请先确认 Git、.NET 10 SDK 和 NuGet 可用。每一步都应成功，出错时不要继续。

```powershell
$ErrorActionPreference = 'Stop'
$root = $PWD.Path
$src = Join-Path $root 'work\manual\KA-src'
$out = Join-Path $root 'work\manual\out'
$rev = 'ec67943fe02da440422eeed5a34842a659a4bb72'
$patch = Join-Path $root 'patches\KA-Music-5.2.11.patch'
if (Test-Path 'work\manual') { throw '请改用新目录' }
git -c core.autocrlf=false clone --depth 1 --branch v5.2.11 https://github.com/Linsxyx/KugouMusic.NET.git $src
if ($LASTEXITCODE -or (git -C $src rev-parse HEAD) -ne $rev) { throw '上游版本不符' }
git -C $src apply --check $patch
if ($LASTEXITCODE) { throw '补丁不匹配' }
git -C $src apply $patch
if ($LASTEXITCODE) { throw '应用补丁失败' }
dotnet publish "$src\src\Apps\KugouAvaloniaPlayer\KugouAvaloniaPlayer.csproj" -c Release -r win-x64 --self-contained false -p:Version=5.2.11 -p:PublishTrimmed=false -p:PublishAot=false -o "$out\KA"
if ($LASTEXITCODE) { throw 'KA 编译失败' }
dotnet publish Source\KADesk.csproj -c Release -r win-x64 --self-contained false -o "$out\App"
if ($LASTEXITCODE) { throw '点歌姬编译失败' }
$env:KA_TEST_SOURCE = $src
$env:KA_TEST_OUT = $out
.\test.cmd
```

这里的程序在 `work\manual\out` 下。手动撤销源码修改：在同一窗口执行 `git -C $src apply -R --check $patch`，检查通过后执行 `git -C $src apply -R $patch`。这不会改变已编译好的文件。只想恢复使用原版，退出补丁版即可。

## 改了什么

- KA 启动时另开一条本机命名管道，退出时关闭。不复用显示主窗口的启动消息，不覆盖原版开始菜单快捷方式。
- 搜歌用 KA 自带的搜索服务。加歌只认 KA 返回的一次性编号，不接受路径、网址或外部曲目。暂停或正好换歌时，把选中的结果暂存在 KA 内存里（最多 24 小时、2,048 条，退出 KA 即失效）。
- 加歌前检查播放模式、当前曲目和已排好的最后一首；加完核对曲目编号、队列位置及顺序。点歌姬按回执认歌，不靠歌名猜测。若加歌时断线，会先找回执，不会直接重发。
- 0.6.5 在第 2 版协议中增加待播删除。只按点歌编号和播放队列条目 ID 同时核对，不按歌名或行号删除。KA 确认后点歌姬才移除对应行。旧补丁不支持删除，请一起更新。
- KA 恢复缓存播放列表时，补丁只读本机点歌姬上次使用的队列文件（%LOCALAPPDATA%\\KADeskSong\\Queues-v02）。核对待播顺序、歌曲 ID、歌名、歌手和时长；全部一致才恢复点歌编号和播放条目的对应关系。不加歌、不切歌、不改收藏。没有存档或无法核对时不接管。
- 点歌姬不再使用窗口遮罩、模拟鼠标或自动还原。只有手动点「读取当前歌单页」时，才通过只读方式查看已打开的歌单。
- 管道限制为当前 Windows 用户，按会话区分。同一用户运行的其他本地程序也可能调用搜索、队列、暂停或切歌命令。请勿在不可信的共用账号下运行。播放器控制不走 HTTP，不向直播挂件开放。

## 验证范围

`test.cmd` 先运行点歌姬离线测试，再在随机命名的测试管道上验证通信。用的是 KA 的实际播放队列类、补丁的入队和删除逻辑、模拟曲目，不读取真实歌单、账号或弹幕。日志在 `work\checks\ka-check.txt`，通信测试输出在终端。

开播前建议手动检查：

1. 在补丁版 KA 里播放你有权使用的歌曲，最小化，然后点「测试搜歌」。确认不弹出 KA，播放队列不变。
2. 需要实际试播时，依次点两首不同的歌。确认两首都在当前歌曲后面且顺序正确，不需要等换歌。点第二首右侧的「删除」，确认两边都只剩第一首点歌，正在播放的歌没变。
3. 连接房间，点「弹幕测试」，用自己的直播间检查弹幕。测试模式不接单，正式点歌前先结束测试。

登录、账号权益、音频播放、真实弹幕和直播画面不属于离线测试范围。
