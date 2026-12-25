# 助教站实时画面部署

这是 [游戏控制](../README.md#部署游戏控制)的可选组件。先完成原有 Windows-MCP、Steam、自动屏保和站点本人认证的部署。以下路径相对于 `integrations/career-archive`。游戏机操作走 Windows-MCP，游戏状态走 FM27 MCP。

## 游戏机

1. 校对 [FmLive.cs](../windows/FmLive.cs) 和 [FmScreen.cs](../windows/FmScreen.cs) 的 Steam 路径。采集器只认当前登录会话中匹配的 FM27 主窗口、进程号和启动时间。目标主机名为 `orangepi5-plus`，须解析到原局域网段内唯一的 IPv4 地址。换网段需要同步检查目标限制、站点网络和媒体配置。
2. 在开发机用 x64 .NET Framework 4.8 构建两个 Windows 应用。按[安装屏保组件](../README.md#安装屏保组件)构建屏保，采集器用下列命令。在游戏退出后，通过 Windows-MCP 更新 `%LOCALAPPDATA%\Windows-MCP\FmScreen.exe`。将 `FmLive.exe`、`ffmpeg.exe`、`publish.key` 放在 `%LOCALAPPDATA%\FM27-Live`，仅允许本机用户与 SYSTEM 访问。无需新增登录任务。
3. 使用支持 [gfxcapture](https://ffmpeg.org/ffmpeg-filters.html#gfxcapture)、Intel QSV 和 SRT 的 [FFmpeg](https://www.gyan.dev/ffmpeg/builds/) 9.1 essentials x64。`EncoderHash` 固定了实测程序的 SHA-256。更换版本需重新验证窗口捕获、硬件编码和资源占用。硬编不可用时停止，不转为软件编码。
4. 用密码学安全随机源生成 20 字节，写成 40 个小写十六进制字符，`publish.key` 用无 BOM 的 ASCII。私下将同一份密钥交给下面的配置生成器。密钥只用于游戏机向 Orange Pi 发布流。FFmpeg 运行时其命令行含 SRT 口令，不记录或分享完整进程参数、配置和调试日志。二进制和密钥均留在受保护的部署目录。

```powershell
& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /out:FmLive.exe .\windows\FmLive.cs
```

## Orange Pi

1. 使用 [MediaMTX v1.23.0](https://github.com/bluenviron/mediamtx/releases/tag/v1.23.0) Linux ARM64 的 `mediamtx`，本次二进制 SHA-256 为 `05fe5bb1cd79c9c791ed65a6fac95b55b202e439f8bdb7d97113dba69afe3e67`。放在 `live/mediamtx`，权限 0755。升级时重新核对随附的 `hls.min.js` 与 [播放器](../web/live.jsx)中固定的完整性摘要。
2. 核实 Orange Pi 和 Shawn 当前局域网 IPv4 地址。在受保护目录执行 `python3 live/settings.py "$PI_IP" "$SHAWN_IP" < "$KEY_FILE" > "$PRIVATE_CONFIG"`，生成前设 `umask 077`。将配置安装至 `/etc/server-maintain/fm27-career/live.yml`，属主 10000:10000，权限 0400。移除临时副本。该配置仅接受 Shawn 在随机会话路径上的加密 SRT 发布，关闭录像。IP 变化时重新生成。
3. 在 `/opt/fm27-career-archive` 按原流程更新网页、ARM64 服务、`windows/winpc.py` 和 `live/`。将 [compose.live.yaml](../compose.live.yaml) 作为 `compose.override.yaml` 合并，项目 `.env` 中设置 `FM27_LAN_ADDRESS` 为上述 Orange Pi 局域网地址。检查 `archive` 保留原 PostgreSQL 套接字和只读的 `/run/fm27-live`，且不挂载 Docker 套接字。媒体容器限制 0.8 核和 224 MiB 内存，重启策略为 `no`。
4. 安装以下文件。`fm27-live@.service` 复用已核实过 LAN_DNS 和 Windows-MCP 凭据路径的模板。仅 `media` 单元的固定启停命令使用宿主 Docker。项目名须对应 `fm27-career-archive-live-1`。创建媒体容器后保持停止，日常启动站点不带 `viewing` 配置。启用套接字后仅更新网页容器。

```bash
# 在 Orange Pi 部署目录中以管理员身份执行
install -m 644 windows/fm27-live.socket /etc/systemd/system/
install -m 644 windows/fm27-windows@.service /etc/systemd/system/fm27-live@.service
install -m 644 live/fm27-media.socket live/fm27-media@.service /etc/systemd/system/
systemctl daemon-reload
docker compose --profile viewing create --build live
systemctl enable --now fm27-live.socket fm27-media.socket
docker compose up -d --no-deps --build archive
```

5. 将 [nginx.conf](../nginx.conf) 更新到 `/etc/nginx/server-maintain-apps.d/fm27-career.conf`，`nginx -t` 通过后重载。控制请求和 HLS 片段都走站点认证。只在观看期间绑定 Orange Pi 局域网地址的 UDP 18890（SRT）和 18189（WebRTC）。不对外转发这些端口。WHEP 和 HLS 的 TCP 端口只在独立的容器网络可用。

## 验收和停用

- 使用单机副本进入实际比赛，保持本机 OLED 黑屏。分别验证黑屏后首次打开、播放中遮罩状态、实时帧变化和全屏。默认最高 1280×800、24 帧/秒、3.2 Mbit/s，省流最高 960×600、15 帧/秒、1.6 Mbit/s。WebRTC 不通时检查同源兼容播放。手机真机与外网需分别验收。
- 停止观看、隐藏页面、模拟断线、正观看时正常退出游戏。`FmLive` 每 250 毫秒复核窗口，退出时由 Windows 作业对象回收编码器。网页每 7 秒续期，游戏机和转发各自有 20 秒超时。核实游戏未开时无 `FmScreen`、`FmLive`、该目录的 `ffmpeg` 进程及对应电源请求。`docker inspect -f '{{.State.Pid}} {{.HostConfig.RestartPolicy.Name}}' fm27-career-archive-live-1` 应显示 `0 no`，`ss -lnu` 不再有两个媒体端口。两个本地 systemd 套接字可以保留，无需常驻转发进程。
- 停用时先结束观看，移除站点可选配置并重建 `archive`，关闭两个新增套接字并确认媒体容器已停止。游戏正常退出后移走 `FM27-Live` 内的组件，原屏保即可继续单独工作。保留原 `fm27-windows.socket`、游戏控制、采集与派发配置。
