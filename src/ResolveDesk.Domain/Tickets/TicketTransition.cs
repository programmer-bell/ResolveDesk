namespace ResolveDesk.Domain.Tickets;

public enum TicketTransition
{
    Claim,
    Assign,
    StartWork,
    WaitOnCustomer,
    Resume,
    Resolve,
    Reopen,
    Close
}
