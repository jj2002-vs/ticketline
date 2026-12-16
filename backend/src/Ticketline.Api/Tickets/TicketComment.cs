using Ticketline.Api.Users;

namespace Ticketline.Api.Tickets;

/// <summary>
/// A message on a ticket. Public replies are seen by the requester; internal notes only by agents and admins.
/// Deleting keeps the row (with the text removed) so the conversation still reads in order.
/// </summary>
public sealed class TicketComment
{
    public long Id { get; private set; }

    public int TicketId { get; private set; }
    public Ticket Ticket { get; private set; } = null!;

    public Guid AuthorId { get; private set; }
    public AppUser Author { get; private set; } = null!;

    /// <summary>Null once the comment has been deleted.</summary>
    public string? Body { get; private set; }

    public bool IsInternal { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? EditedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    public bool IsDeleted => DeletedAt is not null;

    public static TicketComment Create(int ticketId, Guid authorId, string body, bool isInternal, DateTimeOffset now) => new()
    {
        TicketId = ticketId,
        AuthorId = authorId,
        Body = body,
        IsInternal = isInternal,
        CreatedAt = now,
    };

    public void Edit(string body, DateTimeOffset now)
    {
        Body = body;
        EditedAt = now;
    }

    public void Delete(DateTimeOffset now)
    {
        Body = null;
        DeletedAt = now;
    }
}
