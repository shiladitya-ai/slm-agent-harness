using System.Text.Json;

namespace SpindleHarness.Core;

// Phase 4a — Local ticket store (locked design §2.3 checkpoint/resume,
// §10 step 1 local provider). One JSON file per ticket under
// .spindle/tickets/, written atomically (temp file + rename) after every
// station transition, so kill/crash/machine-sleep resumes from the last
// checkpoint. Chat context and process memory are never the state.

public sealed class TicketStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _dir;

    public TicketStore(string workspaceRoot)
    {
        _dir = Path.Combine(workspaceRoot, ".spindle", "tickets");
    }

    public string DirectoryPath => _dir;

    private string PathFor(string ticketId)
    {
        // Ticket ids are harness-generated; refuse anything path-like.
        if (ticketId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            ticketId.Contains("..", StringComparison.Ordinal))
            throw new ArgumentException($"invalid ticket id: {ticketId}");
        return Path.Combine(_dir, ticketId + ".json");
    }

    /// Atomic save: write temp in the same directory, then rename over the
    /// target. A crash mid-write leaves the previous checkpoint intact.
    public void Save(TicketWorkOrder ticket)
    {
        Directory.CreateDirectory(_dir);
        ticket.UpdatedAt = DateTimeOffset.UtcNow;
        var path = PathFor(ticket.Id);
        var tmp = path + $".tmp-{Guid.NewGuid():N}";
        File.WriteAllText(tmp, JsonSerializer.Serialize(ticket, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public TicketWorkOrder? Load(string ticketId)
    {
        var path = PathFor(ticketId);
        if (!File.Exists(path)) return null;
        var ticket = JsonSerializer.Deserialize<TicketWorkOrder>(
            File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"ticket file unreadable: {path}");
        if (ticket.SchemaVersion < TicketWorkOrder.CurrentSchemaVersion - 1)
            throw new InvalidDataException(
                $"ticket schemaVersion {ticket.SchemaVersion} too old; migration required (§2.5)");
        return ticket;
    }

    public IReadOnlyList<TicketWorkOrder> List()
    {
        if (!Directory.Exists(_dir)) return Array.Empty<TicketWorkOrder>();
        return Directory.EnumerateFiles(_dir, "ticket-*.json")
            .Select(f => Load(Path.GetFileNameWithoutExtension(f)))
            .Where(t => t is not null).Cast<TicketWorkOrder>()
            .OrderBy(t => t.CreatedAt).ToList();
    }

    /// Checkpoint one station transition and persist immediately. This is
    /// the unit of durability: every transition lands on disk before the
    /// next station starts, with budget added cumulatively.
    public TicketWorkOrder Checkpoint(string ticketId, string station, StationState state,
        IEnumerable<string>? evidence = null, BudgetConsumed? budgetDelta = null,
        string? handoffPacketRef = null, string? skipJustification = null)
    {
        var ticket = Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var entry = ticket.Station(station)
            ?? throw new InvalidOperationException($"station not in plan: {station}");
        entry.State = state;
        entry.UpdatedAt = DateTimeOffset.UtcNow;
        if (state == StationState.Running) entry.Attempts++;
        if (evidence is not null) entry.Evidence.AddRange(evidence);
        if (handoffPacketRef is not null) entry.HandoffPacketRef = handoffPacketRef;
        if (skipJustification is not null) entry.SkipJustification = skipJustification;
        if (budgetDelta is not null) ticket.Budget.Add(budgetDelta);
        Save(ticket);
        return ticket;
    }

    /// Resume report from the ticket alone: what is verified-not-repeated,
    /// where work continues, and the cumulative budget already spent.
    public sealed record ResumeReport(
        string TicketId, string? NextStation, bool InterruptedMidStation,
        IReadOnlyList<string> Completed, IReadOnlyList<string> SkippedVerified,
        BudgetConsumed Budget);

    public ResumeReport Resume(string ticketId)
    {
        var ticket = Load(ticketId)
            ?? throw new InvalidOperationException($"ticket not found: {ticketId}");
        var next = ticket.NextStation();
        return new ResumeReport(
            ticket.Id,
            next?.Station,
            next?.State == StationState.Running,
            ticket.StationPlan.Where(s => s.State == StationState.Completed)
                .Select(s => s.Station).ToList(),
            ticket.StationPlan.Where(s => s.State == StationState.SkippedVerified)
                .Select(s => s.Station).ToList(),
            ticket.Budget);
    }
}
