namespace LocalMediaManager.Bridge;

public static class ImageTicketHttp
{
    public static async Task<IResult> IssueAsync(string resourceType, long resourceId,
        ResourceAccessTicketService tickets, ImageAssetService images, CancellationToken token)
    {
        if (resourceType.Equals("actor", StringComparison.OrdinalIgnoreCase) && await images.ResolveActorAsync(resourceId, token) is null)
            return Results.Ok(new { hasImage = false });
        var ticket = tickets.Issue(resourceId, "image", ResourceAccessTicketService.DefaultImageLifetime, resourceType: resourceType.ToLowerInvariant());
        return Results.Ok(new { token = ticket.Token, expiresAt = ticket.ExpiresAt, hasImage = true });
    }
}
