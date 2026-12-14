using WorkWeave.API.Domain.Enums;
using WorkWeave.API.Workflows.Models;
using WorkWeave.API.Workflows.Validation;

namespace WorkWeave.API.Tests;

public class WorkflowGraphValidatorTests
{
    private readonly WorkflowGraphValidator _validator = new();
    private readonly Guid _approverRoleId = Guid.NewGuid();
    private readonly IReadOnlySet<Guid> _validRoles;

    public WorkflowGraphValidatorTests()
    {
        _validRoles = new HashSet<Guid> { _approverRoleId };
    }

    [Fact]
    public void Validate_ValidLinearAndApprovalGraph_ReturnsValid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("validate", WorkflowStepType.AutomatedTask, 2),
            Step("manager_approval", WorkflowStepType.HumanApproval, 3, _approverRoleId, requiresApproval: true, allowRejection: true),
            Step("approved_end", WorkflowStepType.End, 4),
            Step("rejected_end", WorkflowStepType.End, 5)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "validate", "Begin", TransitionTriggerType.Sequential),
            new("validate", "manager_approval", "Submit for Approval", TransitionTriggerType.Conditional, "amount > 1000"),
            new("manager_approval", "approved_end", "Approved", TransitionTriggerType.OnApproved),
            new("manager_approval", "rejected_end", "Rejected", TransitionTriggerType.OnRejected)
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_ReworkCycleAcrossDifferentSteps_ReturnsValid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("review", WorkflowStepType.HumanApproval, 2, _approverRoleId, requiresApproval: true, allowRejection: true),
            Step("rework", WorkflowStepType.AutomatedTask, 3),
            Step("done", WorkflowStepType.End, 4)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "review", null, TransitionTriggerType.Sequential),
            new("review", "done", null, TransitionTriggerType.OnApproved),
            new("review", "rework", null, TransitionTriggerType.OnRejected),
            new("rework", "review", null, TransitionTriggerType.Sequential)
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_MissingStartStep_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("task", WorkflowStepType.AutomatedTask, 1),
            Step("end", WorkflowStepType.End, 2)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("task", "end")
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("exactly one Start step", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_MultipleStartSteps_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start_1", WorkflowStepType.Start, 1),
            Step("start_2", WorkflowStepType.Start, 2),
            Step("end", WorkflowStepType.End, 3)
        };

        var result = _validator.Validate(steps, Array.Empty<CreateWorkflowTransitionRequest>(), _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("exactly one Start step", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_MissingEndStep_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("task", WorkflowStepType.AutomatedTask, 2)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "task")
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("at least one End step", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_DuplicateStepKeysCaseInsensitive_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("Check_Step", WorkflowStepType.AutomatedTask, 2),
            Step("check_step", WorkflowStepType.AutomatedTask, 3),
            Step("end", WorkflowStepType.End, 4)
        };

        var result = _validator.Validate(steps, Array.Empty<CreateWorkflowTransitionRequest>(), _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Duplicate StepKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_TransitionWithUnknownStepKeys_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("end", WorkflowStepType.End, 2)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("missing_from", "end"),
            new("start", "missing_to")
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("unknown FromStepKey", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("unknown ToStepKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_SelfLoopTransition_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("task", WorkflowStepType.AutomatedTask, 2),
            Step("end", WorkflowStepType.End, 3)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "task"),
            new("task", "task"),
            new("task", "end")
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("cannot target the same step", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_HumanApprovalWithoutAssignedRole_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("approve", WorkflowStepType.HumanApproval, 2, assignedRoleId: null, requiresApproval: true),
            Step("end", WorkflowStepType.End, 3)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "approve"),
            new("approve", "end", null, TransitionTriggerType.OnApproved)
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("must specify a valid AssignedRoleId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_HumanApprovalWithUnknownRole_ReturnsInvalid()
    {
        var unknownRoleId = Guid.NewGuid();
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("approve", WorkflowStepType.HumanApproval, 2, assignedRoleId: unknownRoleId, requiresApproval: true),
            Step("end", WorkflowStepType.End, 3)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "approve"),
            new("approve", "end", null, TransitionTriggerType.OnApproved)
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("unknown AssignedRoleId", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_InvalidConfigurationJson_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            new CreateWorkflowStepRequest(
                "task",
                "Task",
                null,
                WorkflowStepType.AutomatedTask,
                2,
                null,
                null,
                false,
                false,
                "{ invalid json",
                0,
                0),
            Step("end", WorkflowStepType.End, 3)
        };

        var result = _validator.Validate(steps, Array.Empty<CreateWorkflowTransitionRequest>(), _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("invalid ConfigurationJson", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_EmployeeRevisionLoop_ReturnsValid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("manager_approval", WorkflowStepType.HumanApproval, 2, _approverRoleId, requiresApproval: true, allowRejection: true),
            Step("revise_submission", WorkflowStepType.EmployeeRevision, 3),
            Step("end", WorkflowStepType.End, 4)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "manager_approval"),
            new("manager_approval", "end", null, TransitionTriggerType.OnApproved),
            new("manager_approval", "revise_submission", null, TransitionTriggerType.OnRejected),
            new("revise_submission", "manager_approval", null, TransitionTriggerType.Sequential, null, 1, true)
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Validate_EmployeeRevisionWithoutOutgoingTransition_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("manager_approval", WorkflowStepType.HumanApproval, 2, _approverRoleId, requiresApproval: true, allowRejection: true),
            Step("revise_submission", WorkflowStepType.EmployeeRevision, 3),
            Step("end", WorkflowStepType.End, 4)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "manager_approval"),
            new("manager_approval", "end", null, TransitionTriggerType.OnApproved),
            new("manager_approval", "revise_submission", null, TransitionTriggerType.OnRejected)
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("at least one outgoing transition", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_EmployeeRevisionWithRequiresApproval_ReturnsInvalid()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("manager_approval", WorkflowStepType.HumanApproval, 2, _approverRoleId, requiresApproval: true, allowRejection: true),
            Step("revise_submission", WorkflowStepType.EmployeeRevision, 3, requiresApproval: true),
            Step("end", WorkflowStepType.End, 4)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "manager_approval"),
            new("manager_approval", "end", null, TransitionTriggerType.OnApproved),
            new("manager_approval", "revise_submission", null, TransitionTriggerType.OnRejected),
            new("revise_submission", "manager_approval")
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("cannot set RequiresApproval to true", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_UnreachableStepAndUnreachableEnd_ReturnsInvalidViaBfs()
    {
        var steps = new List<CreateWorkflowStepRequest>
        {
            Step("start", WorkflowStepType.Start, 1),
            Step("task", WorkflowStepType.AutomatedTask, 2),
            Step("orphan", WorkflowStepType.AutomatedTask, 3),
            Step("end", WorkflowStepType.End, 4)
        };

        var transitions = new List<CreateWorkflowTransitionRequest>
        {
            new("start", "task"),
            new("orphan", "end")
        };

        var result = _validator.Validate(steps, transitions, _validRoles);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("unreachable from Start", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(result.Errors, e => e.Contains("End step must be reachable from Start", StringComparison.OrdinalIgnoreCase));
    }

    private static CreateWorkflowStepRequest Step(
        string key,
        WorkflowStepType type,
        int order,
        Guid? assignedRoleId = null,
        bool requiresApproval = false,
        bool allowRejection = false) =>
        new(
            StepKey: key,
            Name: key,
            Description: null,
            StepType: type,
            SequenceOrder: order,
            AssignedRoleId: assignedRoleId,
            SlaMinutes: null,
            RequiresApproval: requiresApproval,
            AllowRejection: allowRejection,
            ConfigurationJson: null,
            PositionX: 0,
            PositionY: 0);
}
