# MiaoNet 服务端 HTTP 接口

监听地址读取自 `MiaoServer:Http:ListenerPrefix`，默认 `http://localhost:21474/`。`/status` 和 `/metrics` 公开可读。`/player`、`/announce`、`/tickrate` 和 `/gc` 需要在请求头 `X-Api-Token` 中携带 `MiaoServer:Http:ApiToken` 的值，缺失或不匹配返回 `401`。配置为空时不校验，服务端启动时会警告。仅向受信任的网络开放这些接口。

## 管理后台

`MiaoServer:Http:AdminPanel` 默认关闭。启用后从 `/admin/login` 使用论坛 OAuth 登录，需有论坛 `miaonet.adminPanel` 权限；论坛未返回该字段时仅允许论坛管理员访问。若论坛为 `/api/miaonet/admin-user` 配置了 scope，需同时填写 `AdminPanel:Scope`。开发配置中的 `DebugSkipAuth` 会跳过登录，仅限本机调试。

以下请求使用管理会话 Cookie，未登录返回 `401`。示例见 [miaonet.http](./miaonet.http)。

- `GET /admin/api/players`：在线玩家及频道列表。
- `POST /admin/api/kick`：按连接 ID 踢出并临时冻结账号，请求体为 `{ "connectionID": 1, "reason": "原因", "freezeMinutes": 10 }`。
- `POST /admin/api/announce`：发送公告，请求体为 `{ "message": "公告" }`。
- `GET /admin/api/logs?after=<id>&limit=<n>`：服务器日志。
- `GET /admin/api/chat?after=<id>`：聊天与公告，不含私聊。
- `GET /admin/api/metrics`：指标快照与最近约一小时的时间序列。
- `GET /admin/api/settings`：读取当前玩家发帧频率，返回 `{ "tickRate": 60 }`。
- `POST /admin/api/settings/tickrate`：请求体为 `{ "tickRate": 30 }`，生效范围与 [`/tickrate`](#tickrate) 相同。成功返回 `{ "ok": true, "tickRate": 30 }`，无效值返回 `400`。

## `/status`

返回在线连接数以及各频道的情况, 不限制请求方法. 成功时返回 `200 OK` 以及这样的 JSON:

```json
{
  "PlayersCount": 2,
  "TickRate": 60,
  "Channels": [
    {
      "ID": 0,
      "Name": "main",
      "IsPrivate": false,
      "Players": [
        {
          "ID": 5,
          "Name": "wheat",
          "Location": "Celeste/LostLevels A intro-00-past"
        }
      ]
    }
  ]
}
```

`Location` 的内容不透明, 不建议尝试解析它.

## `/tickrate`

服务端启动时从 `MiaoServer:Network:TickRate` 读取客户端常规玩家发帧频率，范围为 1 到 60 Hz，默认值为 60。配置不热重载，服务端重启后生效。运行期间可使用 `PUT /tickrate?rate=5` 即时调整；`rate` 必须是 1 到 60 之间的整数。即时调整对在线和后续加入的客户端生效，可通过 `/status` 的 `TickRate` 查看。冻结开始和结束时客户端仍会立即发帧。

成功返回 `204 No Content`，参数缺失或无效返回 `400 Bad Request`，其他请求方法返回 `405 Method Not Allowed`。

## `/player`

暂时只接受 `DELETE`, 用于踢出玩家, 其它方法返回 `405 Method Not Allowed`. 查询参数:

- `reason`: 必需, 会作为原因发送给客户端
- `cid`: 连接 ID, 只踢出这一个连接
- `aid`: 认证 ID(论坛账号 ID), 踢出该 ID 下的所有连接

`cid` 与 `aid` 需要有其一, 参数异常时返回 `400 Bad Request`, 指定的 `cid` 不在线返回 `404 Not Found`, 其余情况返回 `204 No Content`.

## `/announce`

广播一条服务端聊天消息, 不限制请求方法. 查询参数 `msg` 为空或者纯空白返回 `400 Bad Request`, 否则返回 `204 No Content`.

## `/gc`

立即执行一次阻塞的压缩 Full GC 并等待 finalizer 结束, 不限制请求方法, 总是返回 `204 No Content`.

## `/metrics`

返回在线连接数, 累计的网络指标以及 GC 数据等, 不限制请求方法. 成功时返回 `200 OK` 以及如下 `JSON`:

```json
{
  "OnlinePlayersCount": 2,
  "Metrics": {
    "TcpUploadByBytes": 821980,
    "TcpDownloadByBytes": 1658598,
    "TcpUploadByPackets": 25844,
    "TcpDownloadByPackets": 35463,
    "SessionsCount": 6
  },
  "GC": {
    "TotalAllocatedBytes": 66472352,
    "TotalMemory": 8118432,
    "TotalPauseDuration": "00:00:00.0165670"
  }
}
```
