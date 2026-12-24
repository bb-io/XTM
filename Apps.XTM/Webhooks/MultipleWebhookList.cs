using Apps.XTM.Constants;
using Apps.XTM.Invocables;
using Apps.XTM.Models.Request;
using Apps.XTM.Models.Request.Customers;
using Apps.XTM.Models.Request.Projects;
using Apps.XTM.Models.Response.Projects;
using Apps.XTM.Webhooks.Models.Payload;
using Apps.XTM.Webhooks.Models.Response;
using Blackbird.Applications.Sdk.Common;
using Blackbird.Applications.Sdk.Common.Invocation;
using Blackbird.Applications.Sdk.Common.Webhooks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Net;
using System.Web;

namespace Apps.XTM.Webhooks;

[WebhookList]
public class MultipleWebhookList(InvocationContext invocationContext) : XtmInvocable(invocationContext)
{
    [Webhook("On workflow transitions (manual, multiple)",
        Description = "Triggers when jobs move into active workflow steps or finish a selected step. " +
                      "Starts a separate flight for each matching task in the callback.")]
    [MultipleEvents]
    public async Task<WebhookResponse<List<WorkflowTransitionTaskResponse>>> OnWorkflowTransitionsManualMultiple(
        WebhookRequest request,
        [WebhookParameter] ProjectOptionalRequest projectOptionalRequest,
        [WebhookParameter] CustomerOptionalRequest customerOptionalRequest,
        [WebhookParameter] WorkflowStepOptionalRequest workflowOptionalRequest)
    {
        try
        {
            var hasQueryParams = request.QueryParameters != null! && request.QueryParameters.Any();
            if (string.IsNullOrEmpty(request.Body?.ToString()) && !hasQueryParams)
                return Preflight();

            var payload = ParsePayload(request);
            if (payload?.ProjectDescriptor?.Id is null || payload.Events is null)
                return Preflight();

            var projectId = payload.ProjectDescriptor.Id;

            string? customerId = null;
            if (request.QueryParameters != null! && request.QueryParameters.TryGetValue("xtmCustomerId", out var queryCustomerId))
                customerId = queryCustomerId;

            if (projectOptionalRequest.ProjectId != null && projectOptionalRequest.ProjectId != projectId)
                return Preflight();

            if (customerOptionalRequest.CustomerId != null && customerOptionalRequest.CustomerId != customerId)
                return Preflight();

            if ((!string.IsNullOrEmpty(projectOptionalRequest.ProjectNameContains) ||
                 !string.IsNullOrEmpty(projectOptionalRequest.CustomerNameContains))
                && !await MatchesProjectNameFilters(projectId, projectOptionalRequest))
            {
                return Preflight();
            }

            var flightOnEventTypes = workflowOptionalRequest.TriggerWhenStepFinished == true
                ? new[] { "FINISHED" }
                : new[] { "OPENED", "ACTIVE" };

            var results = payload.Events
                .Where(e => e.Tasks != null && flightOnEventTypes.Contains(e.Type))
                .SelectMany(e => e.Tasks.Select(t => (EventType: e.Type, Task: t)))
                .Where(x => string.IsNullOrEmpty(workflowOptionalRequest.WorkflowStep)
                            || (x.Task.Step != null && IsMatchingWorkflowStep(x.Task.Step, workflowOptionalRequest.WorkflowStep)))
                .Select(x => new WorkflowTransitionTaskResponse(projectId, customerId, x.EventType, x.Task))
                .ToList();

            if (results.Count == 0)
                return Preflight();

            return new WebhookResponse<List<WorkflowTransitionTaskResponse>>
            {
                HttpResponseMessage = new HttpResponseMessage(HttpStatusCode.OK),
                Result = results
            };
        }
        catch (Exception ex)
        {
            var queryParams = request.QueryParameters == null!
                ? string.Empty
                : string.Join(", ", request.QueryParameters.Select(kv => $"{kv.Key}: {kv.Value}"));

            InvocationContext.Logger?.LogError(
                $"[XTM_OnWorkflowTransitionsManualMultiple_Callback] URL params: {queryParams}; Body: {request.Body?.ToString()}; Error: {ex.Message}; Stack trace: {ex.StackTrace}",
                []);

            // Always acknowledge with HTTP 200 so XTM does not treat the delivery as failed.
            return Preflight();
        }
    }

    private static WorkflowTransitionPayload? ParsePayload(WebhookRequest request)
    {
        var body = request.Body?.ToString();
        if (string.IsNullOrEmpty(body))
            return null;

        if (body.StartsWith("additionalData=", StringComparison.Ordinal))
        {
            var additionalDataJson = HttpUtility.ParseQueryString(body)["additionalData"];
            return string.IsNullOrEmpty(additionalDataJson)
                ? null
                : JsonConvert.DeserializeObject<WorkflowTransitionPayload>(additionalDataJson);
        }

        if (body.Contains("additionalData", StringComparison.Ordinal))
        {
            var additionalData = JObject.Parse(body)["additionalData"]?.ToString();
            return string.IsNullOrEmpty(additionalData)
                ? null
                : JsonConvert.DeserializeObject<WorkflowTransitionPayload>(additionalData);
        }

        return JsonConvert.DeserializeObject<BridgeWebhookPayload<WorkflowTransitionPayload>>(body)?.Payload;
    }

    private async Task<bool> MatchesProjectNameFilters(string projectId, ProjectOptionalRequest filter)
    {
        var project = await Client.GetXtmOrDefaultWhenUnavailable<FullProject>(
            $"{ApiEndpoints.Projects}/{projectId}", Creds);

        if (project is null)
            return false;

        if (!string.IsNullOrEmpty(filter.ProjectNameContains) && !project.Name.Contains(filter.ProjectNameContains))
            return false;

        if (!string.IsNullOrEmpty(filter.CustomerNameContains) && !project.CustomerName.Contains(filter.CustomerNameContains))
            return false;

        return true;
    }

    private static bool IsMatchingWorkflowStep(WorkflowStepPayload step, string selectedStep)
    {
        if (string.IsNullOrWhiteSpace(selectedStep))
            return false;

        return new[] { step.WorkflowStepName, step.WorkflowStep }
            .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
            .Any(candidate => NormalizeWorkflowStepName(candidate)
                .StartsWith(NormalizeWorkflowStepName(selectedStep), StringComparison.OrdinalIgnoreCase));
    }

    private static string NormalizeWorkflowStepName(string value) =>
        string.Concat(value.Where(c => !char.IsWhiteSpace(c)));

    private static WebhookResponse<List<WorkflowTransitionTaskResponse>> Preflight() => new()
    {
        HttpResponseMessage = new HttpResponseMessage(HttpStatusCode.OK),
        Result = null,
        ReceivedWebhookRequestType = WebhookRequestType.Preflight
    };
}
