# ResolveDesk: Features and Business Rules

## 1. The problem
Support requests sent by email or chat get lost, have no clear owner, and are answered late.
ResolveDesk gives every request one owner, one status, a deadline and a history.

## 2. Roles
| Role | Can do |
|---|---|
| Customer | Register, create tickets, see and reply to own tickets, reopen or close them |
| Agent | See all tickets, claim unassigned ones, work on tickets assigned to them, add internal notes |
| Admin | Everything an agent can do, plus assign tickets, manage agents and categories, view reports |

Self-registration always creates a Customer. Only an Admin creates Agents. The first Admin is seeded from environment variables.

## 3. Ticket fields
Number (RD-1001, RD-1002 ...), title (5-150 chars), description (10-5000 chars), category, priority, status, customer, assignee, deadlines.

## 4. Status workflow
| From | To | Who | Rule |
|---|---|---|---|
| New | Assigned | Agent (claim) or Admin (assign) | A ticket has at most one assignee |
| Assigned | InProgress | Assignee | |
| InProgress | WaitingOnCustomer | Assignee | Resolution clock pauses |
| WaitingOnCustomer | InProgress | Assignee, or automatic on customer reply | Clock resumes |
| InProgress | Resolved | Assignee | A public reply must exist |
| Resolved | InProgress | Owning customer | Within 72 hours; time spent Resolved does not count |
| Resolved | Closed | Owning customer, or automatic after 72 hours | |
| New | Closed | Owning customer | Cancels the request |

Any other transition is rejected. Closed is final. Reassigning keeps the status. Admin may act as assignee on any ticket.

## 5. Priority and SLA (calendar time)
| Priority | First response | Resolution |
|---|---|---|
| Urgent | 1 h | 8 h |
| High | 4 h | 24 h |
| Normal (default) | 8 h | 72 h |
| Low | 24 h | 120 h |

- Customers do not choose priority; Agents and Admins change it.
- First response = first public comment by an Agent or Admin.
- Changing priority recalculates deadlines from creation time plus paused time.
- A background job flags each breach exactly once.

## 6. Other rules
- A customer asking for another customer's ticket gets "not found".
- Customers never see internal notes.
- Every status, assignee and priority change is written to the ticket history. History is never edited.
- If two people change the same ticket at once, the first wins and the second is told to reload.
- Deactivating an Agent returns their unfinished tickets to New, unassigned.
- Tickets are never hard deleted.

## 7. Requirements
**Functional:** authentication, ticket lifecycle, comments, history, search and filter (status, priority, category, assignee, text), pagination (default 20, max 100), dashboard (open, breached, unassigned, per agent).

**Non-functional:** runs with `docker compose up`; no host SDK or database; secrets only in `.env`; automated tests; health checks; structured logs.

## 8. Out of scope for version 1
Email, file attachments, business-hour calendars, multiple organisations, chat.
