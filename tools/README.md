# Windows 版构建与发布

## 本地构建

使用 Windows x64、.NET 10 SDK 和 PowerShell 7。在项目根目录执行以下命令。

```powershell
./tools/publish.ps1 -Tag v0.1.0
./tools/test-packages.ps1 -Tag v0.1.0 -WebView
```

不传 `-Tag` 时，打包脚本使用 HoYoGet.csproj 的 Version。传入 `-Tag` 只改变本次构建。四个包位于 `dist/<tag>/`。开发时可直接运行 `dotnet run --project HoYoGet.csproj`。

| 文件名后缀 | 运行要求 |
| --- | --- |
| self-contained-single.exe | 单文件，内置 .NET |
| self-contained-multi.zip | 完整解压，内置 .NET |
| framework-dependent-single.exe | 单文件，需 .NET 10 Desktop Runtime x64 |
| framework-dependent-multi.zip | 完整解压，需 .NET 10 Desktop Runtime x64 |

所有版本的网页功能均需 Edge WebView2 Runtime。单文件会在首次启动时自行解包。请把程序放在可写目录，用户配置、加密登录会话和浏览器数据保存在可执行文件旁的 `data` 目录。升级时保留该目录，不要上传。

MiSans 常规体、粗体嵌入程序资源，原始版权声明和许可协议随包提供，见 [assets/fonts](../assets/fonts/)。

## 自动发布

1. 在 CNB 创建与 GitHub 同路径的仓库，当前目标为 `VanillaNahida/HoYoGet-Next-windows`。镜像会强制同步分支及标签，CNB 独有的分支和标签可能被覆盖或删除。
2. 在 GitHub 仓库的 Actions Secrets 设置 `CNB_TOKEN`，授予目标仓库推送与 Release 管理权限。需要指定 Git 用户名时设置 `CNB_USERNAME`，默认使用 `cnb`。
3. 推送到 main，最新提交信息同时包含 `build:` 和唯一的版本号，例如 `build: 发布 v0.1.1`。也可在 Actions → Release → Run workflow 手动输入标签。带后缀的预发布版本如 `v0.1.1-rc.1` 使用手动入口。
4. 工作流先构建并检查四个包，再创建标签、发布 GitHub Release 和 CHANGELOG.md，随后依次同步代码和 Release 到 CNB。标签已指向其他提交时停止发布。整个过程不向仓库回写版本号。
5. CNB 同步失败时，先运行 Sync to CNB，再运行 Sync Release to CNB 并填写同一标签。日常推送、删除分支或标签也会触发镜像，每天北京时间 11:17 额外同步一次。

关于页从程序集读取本地版本，优先读取 GitHub 最新正式 Release 的跳转标签，失败时查询 GitHub API 的 tag_name。普通 Git 标签和预发布版本不会作为最新正式版提示。
