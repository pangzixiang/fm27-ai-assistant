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

## 播放与故障定位

点击「开始观看」后，先由 Shawn 校验本次 FM27 的进程、桌面和窗口，再启动转发。网页显示「未在前台」时，按观看按钮可获取具体原因。仅在 [Windows 的会话标志](https://learn.microsoft.com/en-us/windows/win32/api/wtsapi32/ns-wtsapi32-wtsinfoex_level1_w)明确为已锁定时才提示解锁。解锁后让 FM27 回到前台，再点「开始观看」。原来的 OLED 纯黑保护可以保持开启，无需退出游戏或重新读档。

检查站点日志中以 `live preflight` 开头的固定原因码。对应 `locked` 时需解锁 Windows，`desktop` 时先查看本机的登录或系统提示，`minimized` 时还原游戏窗口，`background` 时切回 FM27，`unavailable` 时等游戏窗口加载。窗口预检拒绝后不自动补发。若预检通过但编码器迟迟没有送出连续画面，返回带有 `no-frames` 标记的 504，并记录 `live playback: no initial frames`。此时尚未发放观看租约，网页按原来的 2、4、8 秒间隔重试，每次重新确认同一游戏进程和前台窗口。续期收到 409 表示当前租约已失效。上述两种确定没有有效租约的情形都省去空的停止请求。网络超时或请求在途时仍会尝试停止并由租约兜底。

| 画质 | 画面 | 帧率上限 | 目标码率 |
| --- | --- | ---: | ---: |
| 1080p 60帧 | 1728×1080，保留 16:10 游戏画面，由网页居中显示 | 60 | 8.5 Mbit/s |
| 高清 | 1920×1080，16:10 游戏区为 1728×1080，左右各 96 列黑边 | 20 | 5.2 Mbit/s |
| 标准 | 1280×800 | 24 | 3.2 Mbit/s |
| 省流 | 960×600 | 15 | 1.6 Mbit/s |

- 最高 60 帧档仅手选启用。播放器在 16:9 窗口用 `object-fit: contain` 居中显示 16:10 的画面，两侧黑边不参与编码。游戏机的窗口采集允许每秒最多 120 次更新，给相邻帧的到达时间留出余量。编码使用 1/60 秒时间基和 [FFmpeg 可变帧率模式](https://ffmpeg.org/ffmpeg.html#Advanced-Video-options)，同一时间戳只保留一帧，慢画面不强制补齐到 60 帧。关键帧间隔上限仍为一秒或 60 帧。网页统计使用浏览器报告的总帧数减去丢帧数。升级时同时更新游戏机的 FmLive、转发控制脚本 windows/winpc.py、站点后端和网页。
- 自动画质以标准开始，连续三个至少两秒的采样窗口中每个至少 12 帧且丢帧超过 12%，或连续两次连接失败，会转到省流。保持省流直到用户手动选择或下次打开。手选画质保持原档。直播只使用一个硬件编码器，高清模式通过 QSV 缩放、生成两侧纯黑条并合成。升级编码工具需验证 `vpp_qsv`、`hstack_qsv`、`h264_qsv` 与强制 IDR。
- 自动线路先用 WebRTC，等待首帧超过 7.5 秒、发现连接失败或播放约 6.5 秒没有新帧时尝试同一发布流的 HLS。手选线路只在指定线路重连。播放异常或丢失心跳后，先停止原会话，再依次等 2、4、8 秒重连。持续正常播放 60 秒重置计数。鉴权失败或启动时游戏进程不符直接停止。浏览器报告离线时不保活，40 秒内回到在线状态会先清理旧会话再重连。网页隐藏、游戏退出和手动停止均取消重试。
- 低更新率时，[FFmpeg 的窗口采集](https://ffmpeg.org/ffmpeg-filters.html#gfxcapture)不保证稳定输出帧率，而 [MediaMTX 的 HLS 分段](https://mediamtx.org/docs/references/configuration-file)依赖关键帧。必须同时保留 GOP 帧数上限与[按编码时间强制关键帧](https://ffmpeg.org/ffmpeg.html#Advanced-Video-options)。有新帧且距离上次强制 IDR 满 1 秒即补充一次。完全停止提交帧时由看门狗和前端重连处理。HLS 封装器空闲时限 14 秒，仍受整个转发生命周期约束。既有站点升级后更新受保护配置里的 `hlsMuxerCloseAfter`，保留密钥和原有权限。
- 查当前网页容器的 `live playback:` 分类及 `fm27-media@` 的启停时间。`rtc-wait`、`rtc-stall`、`rtc-failed` 对应首帧等待、停帧及连接失败，`hls-manifest` 表示播放列表加载失败，`network`、`lease`、`capture ended` 分别对应网络离线、续期失败、游戏机采集已结束。仅在收到当前会话的有效停止回执或采集结束回执时记录，收不到回执时需结合代理状态码判断。请勿输出带会话标识的原始 URL、请求体和进程参数。
- 开发机运行 `npm test`，构建后运行 `node web/check-dispatch.mjs`。覆盖重连上限、离线恢复、断网后离页、画质调整、拒绝过期请求、正常静态菜单和持续丢帧。验收时再用实际浏览器验证全屏、低延迟播放、HLS、切换画质、主动断开测试浏览器网络、恢复、重连中停止及退出后的资源释放。

## 验收和停用

- 使用单机副本进入实际比赛，保持本机 OLED 黑屏。分别验证黑屏后首次打开、播放中遮罩状态、实时帧变化和全屏。核对四档画质和两种 1080p 模式的居中效果。最高 60 帧档分别记录游戏提交、接收端解码及网页播放帧率，留意丢帧和冻结。WebRTC 不通时检查同源兼容播放。手机真机与外网需分别验收。
- 停止观看、隐藏页面、模拟断线、正观看时正常退出游戏。`FmLive` 每 250 毫秒复核窗口，退出时由 Windows 作业对象回收编码器。网页每 7 秒续期，游戏机和转发各自有 20 秒超时。核实游戏未开时无 `FmScreen`、`FmLive`、该目录的 `ffmpeg` 进程及对应电源请求。`docker inspect -f '{{.State.Pid}} {{.HostConfig.RestartPolicy.Name}}' fm27-career-archive-live-1` 应显示 `0 no`，`ss -lnu` 不再有两个媒体端口。两个本地 systemd 套接字可以保留，无需常驻转发进程。
- 停用时先结束观看，移除站点可选配置并重建 `archive`，关闭两个新增套接字并确认媒体容器已停止。游戏正常退出后移走 `FM27-Live` 内的组件，原屏保即可继续单独工作。保留原 `fm27-windows.socket`、游戏控制、采集与派发配置。
