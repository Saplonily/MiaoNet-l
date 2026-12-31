using System.Collections.Specialized;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace MiaoNet.Server;

internal sealed partial class MiaoHttpService
{
    private sealed record AdminKickRequest(int? ConnectionID, string? Reason, int? FreezeMinutes);

    private sealed record AdminAnnounceRequest(string? Message);

    private sealed record AdminTickRateRequest(int? TickRate);

    private async Task HandleAdminApiRequestAsync(
        string path,
        NameValueCollection query,
        HttpListenerContext context,
        AdminSessionStore.AdminSession session
    )
    {
        try
        {
            switch (path)
            {
            case "/admin/api/logs":
                await AdminApiLogsAsync(query, context);
                break;
            case "/admin/api/chat":
                await AdminApiChatAsync(query, context);
                break;
            case "/admin/api/players":
                await AdminApiPlayersAsync(context);
                break;
            case "/admin/api/kick":
                await AdminApiKickAsync(context, session);
                break;
            case "/admin/api/announce":
                await AdminApiAnnounceAsync(context, session);
                break;
            case "/admin/api/metrics":
                await AdminApiMetricsAsync(context);
                break;
            case "/admin/api/settings":
                await AdminApiSettingsAsync(context);
                break;
            case "/admin/api/settings/tickrate":
                await AdminApiTickRateAsync(context, session);
                break;
            default:
                context.Response.StatusCode = (int)HttpStatusCode.NotFound;
                break;
            }
        }
        catch (Exception e)
        {
            context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
            logger.LogError(AppEvents.Http, e, "Error when handling admin api request \"{url}\".", context.Request.RawUrl);
        }
    }

    private async Task AdminApiLogsAsync(NameValueCollection query, HttpListenerContext context)
    {
        if (context.Request.HttpMethod != "GET")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        long after = ParseLong(query["after"], -1);
        int limit = ClampLimit(ParseLong(query["limit"], 200), 500);

        var entries = adminLogBuffer.GetAfter(after, limit);
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new
        {
            entries = entries.Select(static e => new
            {
                id = e.Id,
                time = e.Time,
                level = e.Level.ToString(),
                category = e.Category,
                message = e.Message,
                exception = e.Exception,
                scope = e.Scope
            }),
            latest = adminLogBuffer.LatestId
        });
    }

    private async Task AdminApiChatAsync(NameValueCollection query, HttpListenerContext context)
    {
        if (context.Request.HttpMethod != "GET")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        long after = ParseLong(query["after"], -1);
        int limit = ClampLimit(ParseLong(query["limit"], 100), 500);

        var entries = adminChatBuffer.GetAfter(after, limit);
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new
        {
            entries = entries.Select(static e => new
            {
                id = e.Id,
                time = e.Time,
                type = e.Type,
                channel = e.ChannelName,
                player = e.PlayerName,
                authID = e.AuthID,
                content = e.Content
            }),
            latest = adminChatBuffer.LatestId
        });
    }

    private async Task AdminApiPlayersAsync(HttpListenerContext context)
    {
        if (context.Request.HttpMethod != "GET")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        var snapshot = administration.GetStatusSnapshot();
        var players = snapshot.Channels.SelectMany(c => c.Players.Where(p => p.ID > 0).Select(p => new
        {
            connectionID = p.ID,
            name = p.Name,
            authID = p.AuthID,
            channel = c.Name,
            location = p.Location,
            ping = p.Ping
        }));
        var channels = snapshot.Channels.Select(static c => new
        {
            id = c.ID,
            name = c.Name,
            players = c.Players.Length
        });
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new { players, channels });
    }

    private async Task AdminApiKickAsync(HttpListenerContext context, AdminSessionStore.AdminSession session)
    {
        if (context.Request.HttpMethod != "POST")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        AdminKickRequest? request = await ReadJsonBodyAsync<AdminKickRequest>(context);
        if (request?.ConnectionID is not int cid)
        {
            await WriteJsonAsync(context, (int)HttpStatusCode.BadRequest,
                new { ok = false, error = "需要提供 connectionID" });
            return;
        }
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            await WriteJsonAsync(context, (int)HttpStatusCode.BadRequest,
                new { ok = false, error = "需要填写踢出原因" });
            return;
        }
        if (request.FreezeMinutes is not > 0)
        {
            await WriteJsonAsync(context, (int)HttpStatusCode.BadRequest,
                new { ok = false, error = "需要填写临时冻结时间（分钟）" });
            return;
        }
        bool kicked = administration.KickPlayer(cid, request.Reason, request.FreezeMinutes);
        logger.LogInformation(
            AppEvents.Http,
            "Admin {admin} requested kick of connection {cid} with {min} minute(s) freeze: {kicked}. Reason: {reason}.",
            session.UserName, cid, request.FreezeMinutes, kicked, request.Reason
        );
        await WriteJsonAsync(context, (int)HttpStatusCode.OK,
            kicked ? (object)new { ok = true, kicked = 1 } : new { ok = false, error = "未找到该玩家" });
    }

    private async Task AdminApiAnnounceAsync(HttpListenerContext context, AdminSessionStore.AdminSession session)
    {
        if (context.Request.HttpMethod != "POST")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        AdminAnnounceRequest? request = await ReadJsonBodyAsync<AdminAnnounceRequest>(context);
        if (request is null || string.IsNullOrWhiteSpace(request.Message))
        {
            await WriteJsonAsync(context, (int)HttpStatusCode.BadRequest,
                new { ok = false, error = "公告内容不能为空" });
            return;
        }
        administration.Announce(request.Message);
        logger.LogInformation(AppEvents.Http, "Admin {admin} broadcasted announcement: {msg}.", session.UserName, request.Message);
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new { ok = true });
    }

    private async Task AdminApiMetricsAsync(HttpListenerContext context)
    {
        if (context.Request.HttpMethod != "GET")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        var (current, series) = adminMetricsSampler.GetSnapshot();
        var metrics = miaoMetricsService.Get();
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new
        {
            current = new
            {
                time = current.Time,
                onlinePlayers = current.OnlinePlayers,
                channels = current.Channels,
                sessions = metrics.SessionsCount,
                chatMessagesTotal = adminChatBuffer.TotalCount,
                upPacketsPerSecond = current.UpPacketsPerSecond,
                downPacketsPerSecond = current.DownPacketsPerSecond,
                upBytesPerSecond = current.UpBytesPerSecond,
                downBytesPerSecond = current.DownBytesPerSecond,
                uptimeSeconds = adminMetricsSampler.UptimeSeconds,
                gcTotalMemory = GC.GetTotalMemory(false),
                cpuPercent = current.CpuPercent,
                cpuCores = Environment.ProcessorCount,
                allocBytesPerSecond = current.AllocBytesPerSecond
            },
            series = new
            {
                time = series.Select(static s => s.Time),
                onlinePlayers = series.Select(static s => s.OnlinePlayers),
                channels = series.Select(static s => s.Channels),
                upPacketsPerSecond = series.Select(static s => s.UpPacketsPerSecond),
                downPacketsPerSecond = series.Select(static s => s.DownPacketsPerSecond),
                upBytesPerSecond = series.Select(static s => s.UpBytesPerSecond),
                downBytesPerSecond = series.Select(static s => s.DownBytesPerSecond),
                chatMessagesPerInterval = series.Select(static s => s.ChatMessagesPerInterval),
                cpuPercent = series.Select(static s => s.CpuPercent),
                allocBytesPerSecond = series.Select(static s => s.AllocBytesPerSecond)
            }
        });
    }

    private async Task AdminApiSettingsAsync(HttpListenerContext context)
    {
        if (context.Request.HttpMethod != "GET")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new
        {
            tickRate = administration.TickRate
        });
    }

    private async Task AdminApiTickRateAsync(
        HttpListenerContext context,
        AdminSessionStore.AdminSession session
    )
    {
        if (context.Request.HttpMethod != "POST")
        {
            context.Response.StatusCode = (int)HttpStatusCode.MethodNotAllowed;
            return;
        }
        var request = await ReadJsonBodyAsync<AdminTickRateRequest>(context);
        if (request?.TickRate is not int rate || !administration.TrySetTickRate(rate))
        {
            await WriteJsonAsync(context, (int)HttpStatusCode.BadRequest,
                new { ok = false, error = "TickRate 必须是 1 到 60 之间的整数" });
            return;
        }
        logger.LogInformation(AppEvents.Http, "Admin {admin} set tick rate to {rate} Hz.", session.UserName, rate);
        await WriteJsonAsync(context, (int)HttpStatusCode.OK, new { ok = true, tickRate = rate });
    }

    private async Task<T?> ReadJsonBodyAsync<T>(HttpListenerContext context)
    {
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(
                context.Request.InputStream,
                jsonSerializerOptions
            );
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private async Task WriteJsonAsync(HttpListenerContext context, int statusCode, object value)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(context.Response.OutputStream, value, jsonSerializerOptions);
    }

    private static long ParseLong(string? value, long fallback)
        => long.TryParse(value, CultureInfo.InvariantCulture, out long result) ? result : fallback;

    private static int ClampLimit(long limit, int max)
        => (int)Math.Clamp(limit, 1, max);
}
