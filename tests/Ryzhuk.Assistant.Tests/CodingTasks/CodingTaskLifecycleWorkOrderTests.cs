using Microsoft.Data.Sqlite;
using Ryzhuk.Assistant.Core.Storage;
using Ryzhuk.Assistant.Core.Approvals;
using Ryzhuk.Assistant.Core.CodingAgents.Tasks;
using Xunit;

namespace Ryzhuk.Assistant.Tests.CodingTasks;

/// <summary>TASK-012: the optional WorkOrder link of a coding task (validated at submit, hashed, immutable, used by the result).</summary>
[Trait("Category", "Slow")]
public sealed class CodingTaskLifecycleWorkOrderTests : CodingTaskLifecycleTestBase
{
    private const string LinkedWorkOrder = "wo-2026.10-a";

    private static void TamperWorkOrderInDatabase(Harness h, string id, string? workOrderId)
    {
        SqliteConnection.ClearAllPools();
        using var connection = SqliteConnectionFactory.Open(new SqliteConnectionStringBuilder { DataSource = h.DataPaths.DatabasePath }.ToString());
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE coding_tasks SET work_order_id = $workOrderId WHERE id = $id;";
        command.Parameters.AddWithValue("$workOrderId", (object?)workOrderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("bad id")]
    [InlineData("-leading-dash")]
    [InlineData("../escape")]
    [InlineData("line\nbreak")]
    [InlineData("a​b")]
    public void WorkOrder_Submit_InvalidId_Rejected_NothingCreated(string workOrderId)
    {
        using var h = new Harness();

        var result = h.Service.Submit(DefaultPrompt, false, "owner", null, null, null, workOrderId);

        Assert.Equal("work_order_id_invalid", result.ErrorCode);
        Assert.Null(result.Task);
        Assert.Empty(h.Store.List(100));
        Assert.Empty(h.ApprovalStore.ListAll());
    }

    [Fact]
    public void WorkOrder_Submit_TooLongId_Rejected()
    {
        using var h = new Harness();

        Assert.Equal("work_order_id_invalid", h.Service.Submit(DefaultPrompt, false, "owner", null, null, null, new string('a', 129)).ErrorCode);
        Assert.Null(h.Service.Submit(DefaultPrompt, false, "owner", null, null, null, new string('a', 128)).ErrorCode);
    }

    [Fact]
    public void WorkOrder_Submit_Valid_IsStoredAndHashed_NullAndValuesAreDistinct()
    {
        using var h = new Harness();

        var none = h.Submit().Task;
        var linked = h.Submit(workOrderId: LinkedWorkOrder).Task;
        var other = h.Submit(workOrderId: "wo-other").Task;

        Assert.Null(h.Get(none.Id).WorkOrderId);
        Assert.Equal(LinkedWorkOrder, h.Get(linked.Id).WorkOrderId);
        Assert.True(h.Get(linked.Id).HasConsistentResourceHash());
        Assert.Equal(3, new HashSet<string> { none.ResourceHash, linked.ResourceHash, other.ResourceHash }.Count);
    }

    [Fact]
    public async Task WorkOrder_ChangedInTheDatabaseAfterSubmit_NoLongerMatchesTheApprovedHash_NothingRuns()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit(workOrderId: LinkedWorkOrder);
        TamperWorkOrderInDatabase(h, task.Id, "wo-evil");

        Assert.Equal(ApprovalActionOutcome.HashMismatch, (await h.ApproveAsync(approvalId)).Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        Assert.NotEqual(CodingTaskStatus.Quarantined, h.Get(task.Id).Status);
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task WorkOrder_RemovedInTheDatabaseAfterSubmit_NoLongerMatchesTheApprovedHash()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit(workOrderId: LinkedWorkOrder);
        TamperWorkOrderInDatabase(h, task.Id, null);

        Assert.Equal(ApprovalActionOutcome.HashMismatch, (await h.ApproveAsync(approvalId)).Outcome);
        Assert.Empty(h.Executor.Calls);
    }

    [Fact]
    public async Task WorkOrder_Linked_TheResultAnswersThatWorkOrder()
    {
        using var h = new Harness();
        var (task, approvalId) = h.Submit(workOrderId: LinkedWorkOrder);
        Assert.Equal(ApprovalActionOutcome.Approved, (await h.ApproveAsync(approvalId)).Outcome);
        await h.Worker.ProcessAsync(task.Id, CancellationToken.None);

        var done = h.Get(task.Id);

        Assert.Equal(CodingTaskStatus.Quarantined, done.Status);
        var result = CodingTaskResultBuilder.Build(done)!;
        Assert.Equal(LinkedWorkOrder, result.WorkOrderId);
        Assert.Empty(result.Validate());
    }
}
