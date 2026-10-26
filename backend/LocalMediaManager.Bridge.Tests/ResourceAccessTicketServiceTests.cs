using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ResourceAccessTicketServiceTests
{
    [Fact]
    public void Ticket_IsScopedToResourceAndPurpose()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var ticket = service.Issue(7, "stream");
        Assert.NotEqual(string.Empty, ticket.Token);
        Assert.True(service.Validate(ticket.Token, 7, "stream"));
        Assert.False(service.Validate(ticket.Token, 8, "stream"));
        Assert.False(service.Validate(ticket.Token, 7, "image"));
        Assert.False(service.Validate("invalid", 7, "stream"));
    }

    [Fact]
    public void Ticket_Expires()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var ticket = service.Issue(7, "stream", TimeSpan.FromMilliseconds(-1));
        Assert.False(service.Validate(ticket.Token, 7, "stream"));
    }

    [Fact]
    public void OnlyKnownReadPurposesCanBeIssued()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        Assert.Throws<ArgumentException>(() => service.Issue(7, "admin"));
    }

    [Fact]
    public void ImageTicket_IsScopedToResourceType()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var ticket = service.Issue(7, "image", resourceType: "asset");
        Assert.True(service.Validate(ticket.Token, 7, "image", "asset"));
        Assert.False(service.Validate(ticket.Token, 7, "image", "movie"));
        Assert.False(service.Validate(ticket.Token, 7, "image", "actor"));
    }

    [Fact]
    public void StreamAndImageTicketsCannotCrossReadCapabilities()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var stream = service.Issue(8, "stream");
        var image = service.Issue(8, "image", resourceType: "movie");
        Assert.False(service.Validate(stream.Token, 8, "image", "movie"));
        Assert.False(service.Validate(image.Token, 8, "stream"));
    }

    [Fact]
    public void ExpiredImageTicketIsRejected()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var ticket = service.Issue(9, "image", TimeSpan.FromMilliseconds(-1), "actor");
        Assert.False(service.Validate(ticket.Token, 9, "image", "actor"));
        Assert.False(service.Validate(ticket.Token, 9, "image", "actor"));
    }

    [Fact]
    public void UnknownResourceTypeCannotBeIssued()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        Assert.Throws<ArgumentException>(() => service.Issue(7, "image", resourceType: "database"));
    }

    [Fact]
    public void OnlyTheRequestedVideoStreamTicketCanConfirmPlayback()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var stream = service.Issue(7, "stream");
        var other = service.Issue(8, "stream");
        var image = service.Issue(7, "image", resourceType: "movie");

        Assert.False(service.WasStreamRequested(stream.Token, 7));
        Assert.False(service.MarkStreamRequested(stream.Token, 8));
        Assert.False(service.MarkStreamRequested(image.Token, 7));
        Assert.True(service.MarkStreamRequested(stream.Token, 7));
        Assert.True(service.MarkStreamRequested(stream.Token, 7));
        Assert.True(service.WasStreamRequested(stream.Token, 7));
        Assert.False(service.WasStreamRequested(stream.Token, 8));
        Assert.False(service.WasStreamRequested(other.Token, 8));
    }

    [Fact]
    public void ActiveVideoRangeRequestsOutliveTheInitialTwoMinuteTicket()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var playing = service.Issue(7, "stream");
        var unopened = service.Issue(8, "stream");
        var image = service.Issue(9, "image", resourceType: "movie");

        Assert.True(service.MarkStreamRequested(playing.Token, 7));
        Assert.Equal(2, service.PruneExpired(playing.ExpiresAt.AddSeconds(1)));
        Assert.True(service.Validate(playing.Token, 7, "stream"));
        Assert.False(service.Validate(unopened.Token, 8, "stream"));
        Assert.False(service.Validate(image.Token, 9, "image", "movie"));
        Assert.True(service.MarkStreamRequested(playing.Token, 7));
    }

    [Fact]
    public void CleanupRemovesExpiredTicketsWithoutRevokingValidImagesOrStreams()
    {
        var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        var expired = service.Issue(1, "image", TimeSpan.FromMilliseconds(-1), "movie");
        var image = service.Issue(2, "image", resourceType: "actor");
        var stream = service.Issue(3, "stream");

        Assert.Equal(3, service.TicketCount);
        Assert.Equal(1, service.PruneExpired(DateTimeOffset.UtcNow));
        Assert.Equal(2, service.TicketCount);
        Assert.False(service.Validate(expired.Token, 1, "image", "movie"));
        Assert.True(service.Validate(image.Token, 2, "image", "actor"));
        Assert.True(service.Validate(stream.Token, 3, "stream"));
    }

    [Fact]
    public async Task CleanupWorkerStopsWithTheHost()
    {
        using var service = new LocalMediaManager.Bridge.ResourceAccessTicketService();
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);
    }
}
