namespace LocalMediaManager.Bridge;

public static class SmartOrganizationHttp
{
    public static async Task<IResult> RespondAsync(Func<Task<SmartOrganizationReportDto>> sharedRead, CancellationToken token)
    {
        try {
            // The complete call chain, including synchronous SQLite open work, starts off the request thread.
            Task<SmartOrganizationReportDto> read = Task.Run(sharedRead);
            SmartOrganizationReportDto report = await read.WaitAsync(TimeSpan.FromMilliseconds(250), token);
            return Results.Ok(report);
        } catch (TimeoutException) {
            return Results.Json(new {
                status = "pending",
                message = "智能整理正在后台生成，请稍后重试。",
                retryAfterMilliseconds = 1500,
            }, statusCode: StatusCodes.Status202Accepted);
        }
    }
}
