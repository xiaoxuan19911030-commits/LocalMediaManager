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
}
