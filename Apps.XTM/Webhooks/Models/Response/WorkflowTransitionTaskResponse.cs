using Apps.XTM.Webhooks.Models.Payload;
using Blackbird.Applications.Sdk.Common;

namespace Apps.XTM.Webhooks.Models.Response;

public class WorkflowTransitionTaskResponse
{
    [Display("Project ID")]
    public string ProjectId { get; set; }

    [Display("Customer ID")]
    public string? CustomerId { get; set; }

    [Display("Event type")]
    public string EventType { get; set; }

    [Display("Current user")]
    public UserPayload CurrentUser { get; set; }

    [Display("File name")]
    public string FileName { get; set; }

    [Display("Target language")]
    public string TargetLanguage { get; set; }

    [Display("Workflow step name")]
    public string WorkflowStepName { get; set; }

    [Display("Workflow step")]
    public string WorkflowStep { get; set; }

    [Display("Job ID")]
    public string JobId { get; set; }

    public WorkflowTransitionTaskResponse(string projectId, string? customerId, string eventType, TaskPayload task)
    {
        ProjectId = projectId;
        CustomerId = customerId;
        EventType = eventType;
        CurrentUser = task.CurrentUser;
        FileName = task.Filename;
        TargetLanguage = task.TargetLanguage;
        WorkflowStepName = task.Step?.WorkflowStepName ?? string.Empty;
        WorkflowStep = task.Step?.WorkflowStep ?? string.Empty;
        JobId = task.Job?.Id ?? string.Empty;
    }
}
