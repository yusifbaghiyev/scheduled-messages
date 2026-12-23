# Scheduled messages and reminders

This is the part of Talkbit that sends a message later. Talkbit is a messaging platform for companies that I built.
The system itself is private, so I cut this part out to be read on its own. Everything around it is replaced by
small stand-ins: a table of channels, a table of messages and a sender that only stores the message.

## The problem

A message promised for 09:00 must go out once. Not twice when two servers run the worker, and not zero times when
the server restarts at 08:59 or dies in the middle of the send. Until the last moment its author may still edit it
or take it back, and the worker must never send a text the author has already replaced.

## The rules

- A member of a channel can schedule a message from one minute to one year ahead. One person holds at most 100
  scheduled messages.
- Every 30 seconds a worker lists the rows whose time has come and takes them one by one. Taking a row is a single
  conditional `UPDATE` from Pending to Sending. Two workers may list the same row, but only one of them takes it.
- The row is read after it is taken, never before. What goes out is the text as it is at that moment.
- The send carries the row's id as its idempotency key. If the worker dies after the send and before it deletes
  the row, the next try stores nothing new.
- A sent row is deleted. A refused one, for example because the author has left the channel, stays as Failed with
  the reason. Editing a failed message puts it back in line, and that is how it is retried.
- A claim older than five minutes belongs to a worker that died, so the row is taken again. A send that keeps
  throwing is tried again every five minutes until the message is an hour past its time. Then it is marked Failed.
- A message that is being sent can be neither edited nor cancelled. The status is a concurrency token, so an edit
  that read the row before the worker took it is refused when it saves.
- A quoted message that was deleted in the meantime does not stop the message. It goes out without the quote.
- A reminder is one per person per message. Setting it again moves it, with one `INSERT ... ON CONFLICT`. One
  person holds at most 200 reminders, and moving an old one never counts against that.
- A reminder set again while the old one is firing survives. The worker deletes the row only while its own claim
  is still on it, and setting the reminder again clears the claim.
- A reminder about a deleted message, or for someone who has left the channel, ends without a notification.

## Example

The sample host needs PostgreSQL. On start it creates the tables and adds one channel with two members and one
message.

```
docker compose up -d
dotnet run --project src/ScheduledMessages.Api --urls http://localhost:5080
```

There is no sign-in. The `X-User-Id` header says who is calling. Schedule a message for a time a little more than
a minute ahead, in UTC:

```
curl -X POST http://localhost:5080/api/channels/c0000000-0000-0000-0000-000000000001/scheduled-messages \
  -H "X-User-Id: a0000000-0000-0000-0000-000000000001" -H "Content-Type: application/json" \
  -d '{"content": "Stand-up moves to 10:00 tomorrow", "scheduledForUtc": "2027-03-01T06:10:08Z"}'
```

```
{"id":"01a2a184-6986-7d5e-ad7f-1663980d6486"}
```

A time less than a minute ahead is refused:

```
{"error":"The scheduled time must be at least a minute ahead and within a year","code":"ScheduleTimeOutOfRange"}
```

Until its time the message is on the author's list, `GET .../scheduling`:

```
{"scheduledMessages":[{"id":"01a2a184-6986-7d5e-ad7f-1663980d6486",
  "channelId":"c0000000-0000-0000-0000-000000000001","content":"Stand-up moves to 10:00 tomorrow",
  "replyToMessageId":null,"scheduledForUtc":"2027-03-01T06:10:08Z","status":"Pending","failureCode":null}],
 "reminders":[]}
```

Within 30 seconds after its time the worker writes one line, the list is empty again and `GET .../messages` shows
the message in the channel:

```
info: ScheduledMessages.Worker.SchedulingWorker[0]
      Sent scheduled message 01a2a184-6986-7d5e-ad7f-1663980d6486 to channel c0000000-0000-0000-0000-000000000001 (was due 2027-03-01 06:10:08Z)
```

The other calls, all under `/api/channels/{channelId}`:

```
PUT    /scheduled-messages/{id}          new text and time, also the way to retry a failed message
DELETE /scheduled-messages/{id}          cancel
PUT    /messages/{messageId}/reminder    set or move a reminder, the body is {"remindAtUtc": "..."}
DELETE /messages/{messageId}/reminder    clear it
```

The seeded message to try a reminder on is `e0000000-0000-0000-0000-000000000001`. A reminder that fires is one
log line here.

## Where to look

- `Worker/SchedulingWorker.cs` is the sweep: list, claim, send, then delete or mark as failed.
- `Persistence/SchedulingRepository.cs` holds the SQL the rules lean on: the conditional claim, the upsert of a
  reminder and the delete that checks the claim.
- `Domain/ScheduledMessage.cs` is the row and what its author may do to it. `Domain/MessageScheduling.cs` has the
  limits.
- `Application` has one file for each thing a user can ask for. Each handler returns a `Result` with a code, and
  the controller in `ScheduledMessages.Api` turns it into a response.
- `Application/IMessageSender.cs` is the one interface the send pipeline of the full system is reduced to.
  `StandIns` implements it, together with the channel tables.

The tests are the most exact description of the rules. Each test name is one rule. The ones that need two workers
or an edit in the middle of a sweep stop a send half-way and act while it waits, so they do not depend on timing.

```
dotnet test
```

It needs the .NET 10 SDK and Docker. The tests start their own PostgreSQL container.

## What is not here

In the full system the send is a long path: attachments, mentions, notifications to phones, live updates to the
people who have the channel open. It also checks the author's account and permissions again at the moment of the
send. All of that is behind `IMessageSender` here. Sign-in, permissions, request limits and the same feature for
direct messages are left out as well.

Some limits are worth knowing:

- A message goes out up to 30 seconds after its time. One that fell due while the server was down goes out when it
  is back, however late.
- One sweep takes at most 50 messages and 50 reminders. If more fall due together, the rest wait for the next one.
- A reminder is delivered at least once, not exactly once. If the worker dies between the notification and the
  delete, the reminder fires again five minutes later. A scheduled message does not have this problem, because of
  its key.
- While a send keeps throwing, the row stays in Sending and its author cannot cancel it until the worker gives up.
- Time is the clock of the server that runs the worker, not of the database. Servers whose clocks are far apart
  would disagree about which claim is stale.
- The caps of 100 and 200 are checked before the insert and without a lock, so two requests at the same moment
  can go one over.

There is no licence file. The code is published to be read.
