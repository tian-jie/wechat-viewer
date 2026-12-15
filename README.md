# 微信聊天归档 Viewer

一个本机只读的微信归档浏览器。后端使用 ASP.NET Core / .NET 10，前端使用 Vue 3 和 TDesign，布局参考微信桌面版。

# 最简单的用法
1. 用微信解密工具，将加密的微信数据库，解密成 sqlite db 数据库文件和 media/ 目录，可以参考 [my-wechat](https://github.com/tian-jie/my-wechat)
2. 打开本程序，release 里有各种平台的包，下载下来后打开程序，目录选择解密的 sqlite db 和 media 目录所在的那个目录。就可以查看备份出来的微信聊天记录了。
3. 如果需要增量备份，可以继续参考[my-wechat](https://github.com/tian-jie/my-wechat)，再次备份出，但注意要基于上次的 sqlite db 和 media 目录，把解密数据放在这个目录下，再次做导出 (export)，这样就可以得到一个完整的 sqlite db 和完整的 media 目录，再用本软件打开这个目录即可查看所有的聊天记录了。

如何常规使用：
1. 你可以把本程序（单机版）+db+media 都拷贝到 U 盘里，随时随地打开查看
2. 如果家里有小主机/服务器/NAS/Docker，可以将 web 版部署到 docker 里，在任何地方拿手机就可以随时随地地查看（注意安全，这种情况启动 docker 的时候一定记得要加 --password '换成你的随机长密码' 这个参数，会让你的数据多一层保护）
3. 部署在仅内网访问，只回家才能看
4. 部署在仅内网访问，通过第三方工具 vpn 到家里内网，随时随地可以访问。

## 启动

需要 .NET 10 SDK 和 Node.js 22.12+（或 20.19+）。在本项目根目录执行：

```bash
npm --prefix frontend ci
npm --prefix frontend run build
dotnet run --project server
```

打开 <http://127.0.0.1:5080>。未设置 `Archive__Path` 时，本地默认读取兄弟项目 `../wechat-archive/wxarchive_data` 下的 `archive.db` 和 `media/`，不需要导入 `index.html` 或 `export.jsonl`。也可用 `Archive__Path` 指定其他归档目录的绝对路径。

如果想在本地也用 `data/`，在项目根目录创建指向**整个归档目录**的软链接，并显式指定它：

```bash
ln -s ../wechat-archive/wxarchive_data data
Archive__Path="$PWD/data" dotnet run --project server
```

本地不会自动查找项目根目录下的 `data/`。不要单独把 `media/` 做成软链接，后端不会读取这样的媒体目录。

前端开发时保持后端运行，另开终端执行 `npm --prefix frontend run dev`；Vite 会代理 `/api` 到后端。

本机运行默认无需登录。若要为构建好的网页启用密码，使用 `dotnet run --project server -- --password '你的密码'`，然后访问后端地址 <http://127.0.0.1:5080>。

## 桌面版

桌面版使用 Tauri 窗口，界面不变。安装包内含 Vue 界面、自包含的 .NET 后端和 SQLite；使用者不需要安装 .NET、Node.js 或 Rust。聊天记录不会打入安装包，也不会被复制或修改。Windows 安装包内含 WebView2 离线安装器（需要时安装）。

启动时按以下优先级查找包含 `archive.db` 和 `media/` 的归档目录：

1. 启动参数 `--archive <目录>`，例如 `.\wechat-viewer.exe --archive "D:\微信归档"`。
2. 环境变量 `Archive__Path`。
3. 上次通过文件夹选择器选中的目录（其中仍能找到 `archive.db` 时）。
4. 可执行程序旁的 `data/`。macOS 放在 `.app` 旁而不是包内；Linux AppImage 放在 `.AppImage` 旁。
5. 系统文件夹选择器；取消即退出。

要覆盖记住的目录，可先关闭应用，再用 `--archive` 启动。这个参数只影响本次运行。程序通过随机回环端口访问只读后端，只有获得本次会话的桌面窗口才能读取归档；关闭应用会停止后端。聊天里的外部链接由系统默认浏览器打开。音视频格式仍取决于系统 WebView 支持的编解码器。

### 构建安装包

在对应架构的机器上准备 .NET 10 SDK、Node.js 22.13+（建议使用最新的 22.x）、稳定版 Rust 和 [Tauri 平台构建依赖](https://v2.tauri.app/start/prerequisites/)，然后在项目根目录运行：

```bash
npm ci
npm --prefix frontend ci
npm run desktop:build
```

脚本先构建 Vue，再发布并用临时归档验证单文件后端，最后打包 Tauri 应用。安装包位于 `src-tauri/target/<target>/release/bundle/`：

| 平台 | 安装包 |
| --- | --- |
| Windows x64 | `nsis/` 下的安装程序 `.exe`；安装后的应用包含单独的后端程序，并非单文件绿色版 |
| macOS 15+ ARM64 / Intel | `dmg/` 下的磁盘映像（两种架构分别构建） |
| Linux x64 | `appimage/` 下的 `.AppImage` 和 `deb/` 下的 `.deb` |

Linux 版需要系统提供 [.NET 的原生库依赖](https://learn.microsoft.com/dotnet/core/install/linux-ubuntu#dependencies)，不需要 .NET Runtime；AppImage 可能需要系统的 FUSE 兼容库。仅构建 macOS `.app` 可用 `npm run desktop:build -- --bundles app`。

发布 GitHub Release（含预发布）后，**Desktop packages** 会用该标签对应的代码构建。四种目标都构建成功后，五个安装包会上传到该 Release 的 **Assets**。安装包版本读取 [Tauri 配置](src-tauri/tauri.conf.json)，发版前请更新该版本。也可以手动运行这个工作流，仅生成 Actions 构建产物，不上传到 Release。默认未配置 Windows 代码签名或 macOS 公证，系统可能提示来源未经验证。

## Docker

容器默认读取 `/data/archive.db` 和 `/data/media/`，不需要额外设置环境变量。将宿主机上包含 `archive.db` 和 `media/` 的目录用 `-v` 绑定到 `/data`；请将示例中的 `/absolute/path/to/wxarchive_data` 替换为实际目录的绝对路径，而不是数据库文件路径。

在项目根目录执行：

```bash
docker build -t wechat-viewer .
docker run --rm --name wechat-viewer \
  -p 127.0.0.1:5080:5080 \
  -v "/absolute/path/to/wxarchive_data:/data:ro" \
  wechat-viewer --password '换成你的随机长密码'
```

打开 <http://127.0.0.1:5080>，输入容器启动时指定的密码，不需要用户名。`--password` 放在镜像名之后；未提供有效密码时容器不会启动服务。登录会在 12 小时后或容器重启后失效。拥有 Docker 管理权限的人可以查看容器的启动参数。

`:ro` 表示只读，归档不会打包进镜像。请确认宿主机目录已存在，且容器内的非 root 用户有权读取归档。如果本机 5080 端口已被占用，可改为 `-p 127.0.0.1:5081:5080`，然后访问 5081。

无论是本地还是 Docker，只要所选目录下的 `archive.db` 缺失或无法打开，服务就会记录错误并退出，不会尝试其他路径。

## 使用

- 左栏按最近消息排序，输入会话名可过滤；按回车可搜索归档中的全部消息正文，不受离线 HTML 的 4,000 条限制。
- 点击搜索结果可定位原消息；点「返回最新消息」退出定位。向上滚动到时间线顶部附近会自动加载更早消息，并保留当前阅读位置。
- 每条消息右侧显示时间；联系人或群聊没有昵称时使用占位名称。群消息正文开头的导出发送者 ID 前缀也会隐藏。
- 「拍一拍」以居中的系统提示显示，不显示内部卡片类型。
- 图片预览按原比例放大到视口的可用宽度或高度，不裁切；浏览器支持的视频和音频可直接播放，其他归档文件可下载。没有导出的媒体会显示缺失提示，`wxgf` 等原始格式不在浏览器内解码。
- 归档不包含头像和群成员列表，界面使用占位头像。底部输入区仅保留外观，不连接微信，也不支持发送、通话或修改归档。

服务默认只对本机开放。聊天记录属于私人数据，HTTP 不会加密密码或聊天记录；跨设备访问请使用 HTTPS，不要把端口直接暴露到公网。

## 验证

在项目根目录运行 `npm --prefix frontend run build`，再运行 `dotnet test`。xUnit 集成测试使用 ASP.NET Core 测试宿主和临时 SQLite 归档，不读取本机聊天，也不需要预先启动服务。
