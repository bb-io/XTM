using Blackbird.Applications.Sdk.Common;

namespace Apps.XTM.Polling.Models.Response;

public class WorkflowStepsCompletedResponse
{
    [Display("Completed steps")]
    public List<WorkflowStepCompletedResponse> CompletedSteps { get; set; } = [];

    [Display("Completed steps count")]
    public int Count { get; set; }
}
