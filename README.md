# Blackbird.io XTM

Blackbird is the new automation backbone for the language technology industry. Blackbird provides enterprise-scale automation and orchestration with a simple no-code/low-code platform. Blackbird enables ambitious organizations to identify, vet and automate as many processes as possible. Not just localization workflows, but any business and IT process. This repository represents an application that is deployable on Blackbird and usable inside the workflow editor. 

## Introduction

<!-- begin docs -->

XTM Cloud is a translation management system for creating translation projects, managing multilingual files, and tracking work through localization workflows.

## Before setting up

Before you can connect you need to make sure that:

- You have an XTM Cloud instance with **API access enabled**.
- You have a user with "Project manager" role. This role must be added even if user has an Admin role.

## Connecting

1. Navigate to apps and search for XTM. If you cannot find XTM then click _Add App_ in the top right corner, select XTM and add the app to your Blackbird environment.
2. Click _Add Connection_.
3. Name your connection for future reference e.g. 'My XTM'.
4. For Client fill in your XTM company name, also marked client in the [XTM documentation](https://api.xtm-cloud.com/rest-api/#tag/XTM-Basic/operation/generateToken).
5. For User ID fill in your numeric XTM user ID. Note: **This is not your username**. A known way to retrieve this user ID is to log into your XTM portal, hover on your avatar in the top right corner, and open the avatar image in a new tab. The URL of that image contains your user ID.\*
6. Fill in your XTM user password.
7. Fill in the base URL of your XTM instance, for example `https://xtm.mycompany.com`.
8. Click _Connect_.

\* Do you know a better way to retrieve the User ID? Let us know!

![connecting](image/README/1693487780830.png)

## Actions

### Projects

- **Search projects** Search projects by name, status, activity, customer, or date filters.
    Advanced settings:
    - **Project name**: Filter projects by name.
    - **Status**: Filter projects by status.
    - **Created from**: Only include projects created on or after this date.
    - **Created to**: Only include projects created on or before this date.
    - **Activity**: Filter projects by activity.
    - **Customer IDs**: Only include projects for the selected customers.
    - **Finished from**: Only include projects finished on or after this date.
    - **Finished to**: Only include projects finished on or before this date.
    - **Modified from**: Only include projects modified on or after this date.
    - **Modified to**: Only include projects modified on or before this date.
    - **Name must match exactly**: Return only projects whose name exactly matches the project name filter.
- **Get project** Get details for a project.
- **Create project** Create a project.
    Advanced settings:
    - **Due date**: Set a due date for the project.
    - **Description**: Add a project description.
    - **Project created callback URL**: Use a custom callback URL when the project is created.
    - **Project accepted callback URL**: Use a custom callback URL when the project is accepted.
    - **Project finished callback URL**: Use a custom callback URL when the project is finished.
    - **Job finished callback URL**: Use a custom callback URL when a job is finished.
    - **Analysis finished callback URL**: Use a custom callback URL when project analysis is finished.
    - **Workflow transition callback URL**: Use a custom callback URL when jobs move into workflow steps.
    - **Invoice status changed callback URL**: Use a custom callback URL when invoice status changes.
- **Create new project from template** Create a project from an existing template.
- **Clone project** Create a new project from an existing project.
    Advanced settings:
    - **Name**: Override the cloned project name.
- **Update project** Update a project.
    Advanced settings:
    - **Reference ID**: Set an external reference ID.
    - **Payment status**: Set the payment status.
    - **Proposal approval status**: Set the proposal approval status.
    - **Project manager ID**: Assign a project manager.
    - **Subject matter ID**: Set a subject matter.
    - **Segment locking type**: Control how segments are locked.
    - **Translation memory penalty profile ID**: Set the translation memory penalty profile.
    - **Translation memory tag IDs**: Add translation memory tags.
    - **Terminology penalty profile ID**: Set the terminology penalty profile.
    - **Terminology tag IDs**: Add terminology tags.
- **Add project target languages** Add target languages to a project.
- **Delete project target languages** Remove target languages from a project.
- **Reanalyze project** Reanalyze a project.
- **Delete project** Delete a project.
- **Get project estimates** Get estimates for a project.
- **Download metrics** Download a metrics file for a project.
- **Get bundle metrics** Get metrics for a bundle in a project.
    Advanced settings:
    - **Job ID**: Limit metrics to a specific job.
- **Get project metrics** Get metrics for a project.
    Advanced settings:
    - **Target languages**: Limit metrics to specific target languages.
- **Get project completion** Get completion details for a project.
- **Search jobs in a project** Get Job IDs for a project. Only Project ID is required; no matches return an empty list.
    Advanced settings:
    - **Completed steps**: Only include jobs that have finished every selected workflow step. Select steps from the project's workflow; the picker uses global steps when no project ID is available or XTM returns no workflows for the project.
    - **Target languages**: Limit jobs to any of the selected project target languages.
    - **File name contains** Match any part of the file name, including the extension. Matching ignores case, and jobs must satisfy all filters you set.
- **Get project job** Get completion details for a specific Project ID and Job ID: file name, source file ID, target language, join files type, and workflow steps with status, name, and due date.
- **Get project status** Get the current status of a project.
- **Get project users** Get users assigned to a project.
- **Get project details** Get completion, status, and estimate details for a project.
- **Set project custom field** Set a value for a project custom field.
    Advanced settings:
    - **Text value**: Set a text value.
    - **Date (ISO-8601)**: Set a date value.
    - **Boolean value**: Set an option value.
    - **Multiselect IDs**: Set multiple selected values.
- **Get project custom field** Get a project custom field.
- **Export project analysis** Get raw and normalized project analysis JSON output. The output of this action can be used by another app that supports importing analysis data

### LQA

- **Search LQA reports** Search LQA reports.
    Advanced settings:
    - **Date from**: Only include reports completed on or after this date.
    - **Date to**: Only include reports completed on or before this date.
    - **LQA type**: Limit results to a specific LQA type.

### Files

- **Generate files** Generate files for a project.
    Advanced settings:
    - **Target language**: Generate files for a specific target language.
    - **Job IDs**: Generate files only for specific jobs.
    - **Active workflow steps**: Generate files only for jobs currently in the selected workflow steps.
    - **Include in extended table**: Choose which fields to include in extended table outputs.
- **Download source files as ZIP** Download source files for a project or selected jobs.
- **Download source files** Download source files for a project or selected jobs.
- **Download project file** Download a generated project file.
- **Download all project files** Download project files.
- **Download reference files** Download reference files from a project.
- **Download translated files** Download translated files from a project.
- **Download translated interoperable file** Generate and download two XLIFF files for a single job created by **Upload interoperable source file**. **File** contains the complete translated interoperable content with unit-level translation or review provenance, including excluded strings. **Translation file** contains XTM's offline XLIFF 1.2 with references to the full file's original file, unit, and segment IDs (or segment positions when IDs are absent), while retaining native XTM upload IDs and metadata. Starts TARGET and offline XLIFF generation together, waits for both, and uses the freshly generated offline segment statuses and suggestions for attribution. Removes exclusions added during upload while preserving original `translate="no"` settings, groups, inline content, and interoperability metadata. Use the job ID for the desired target language. Both outputs remain XLIFF, including when the original source was another file format.
    - **Segment mapping**: Matches sources in job order, tolerating entity escaping, embedded markup, inline placeholders, and whitespace differences. Target differences do not block provenance mapping or change the returned content. Split segments require a unique complete alignment within offline groups. Genuine source-text differences and unmatched units still cause an error. This relies on XTM preserving job order; reordered segments with identical normalized sources cannot be distinguished. Logs summarize exact and forgiving matches.
    Advanced settings:
    - **Attribute segments to user**: Choose all segments, only confirmed segments, only changed segments, or no segments. Defaults to only confirmed segments (`signed-off` in offline XLIFF). **All segments** credits the selected workflow assignee even when they accepted an unchanged MT suggestion. **Only changed segments** compares the target with one matching exported suggestion; missing or ambiguous baselines remain unattributed. This comparison does not establish who edited the text or which workflow step changed it. Person provenance describes the selected workflow assignment, not XTM editor history. A unit with mixed eligibility or assignees receives tool provenance without a single person claim.
    - **Provenance type**: Override translation or review provenance. Otherwise, use the selected step's role; Review, Correct, and LQA use review provenance. The selected branch is replaced with XTM tooling and the policy assignee, or no person when attribution does not apply. The other provenance branch and excluded units are preserved.
    - **Workflow step**: Select the manual workflow step whose assigned users receive credit. Defaults to the latest active manual step, or the latest finished manual step if none is active. Automatic steps, including a trailing TM step, are ignored. This selects attribution, not an earlier version of the translation. Offline XLIFF cannot be generated for a historical workflow step through this API.
- **Upload source file** Upload a source file to a project.
    Advanced settings:
    - **Tag IDs**: Apply tags to the uploaded file.
    - **Translation type**: Set the translation type for the uploaded file.
    - **Metadata in JSON format**: Attach metadata to the uploaded file.
    - **Reanalyse project**: Choose whether to reanalyze the project after upload.
    - **Replace existing file with same name**: Replace a source file with the same name already uploaded to the project (`MATCH_NAMES`). When disabled, the file is added and renamed if the name already exists (`NO_MATCH`). When not set, XTM's default (`NO_MATCH`) applies.
- **Upload interoperable source file** Accept any file supported by Blackbird filters and convert it to XLIFF 2.1 before uploading it as a source file to XTM. Units in selected states receive temporary `translate="no"` exclusions, so XTM processes only the remaining segments. Original exclusions and interoperability metadata are preserved. Files without a source language use the project's source language; non-XLIFF filenames receive an `.xlf` suffix. If no segments remain, the XTM upload is skipped. The action returns the prepared file, whether it was uploaded, segment totals, excluded and remaining segment counts, and an approximate source word count for the remaining segments. Units containing both excluded and translatable segments must be split into separate units before upload because XLIFF applies `translate` to the whole unit.
    Advanced settings:
    - **Exclude segments with states**: Select the segment states to exclude from translation. Defaults to **Final**.
    - **Match type**: **Match names** (`MATCH_NAMES`, default) replaces an existing source file with the same name. **No match** (`NO_MATCH`) adds a new file and renames it if the name already exists.
    - **Workflow ID**: Apply a workflow to the uploaded file.
    - **Target languages**: Limit the upload to selected project target languages.
    - **Tag IDs**: Apply tags to the uploaded file.
    - **Translation type**: Set the translation type for the uploaded file.
    - **Metadata in JSON format**: Attach metadata to the uploaded file.
    - **Reanalyse project**: Choose whether to reanalyze the project after upload. Defaults to **No** (`NO`).
- **Upload multiple interoperable files** Convert multiple files supported by Blackbird filters to XLIFF 2.1 and upload them to XTM in a single batch request with per-file target language and workflow ID settings. Units in selected states receive temporary `translate="no"` exclusions, so XTM processes only the remaining segments. Original exclusions and interoperability metadata are preserved. Files with no remaining translatable segments are prepared and returned with `Uploaded = false`, and skipped from the XTM upload.
    Positional inputs:
    - **Files**: Source files to convert and upload.
    - **Target languages**: One target language per file, matched by position.
    - **Workflow IDs**: Optional workflow ID per file, matched by position.
    Advanced settings (applied to the whole batch):
    - **Exclude segments with states**: Select the segment states to exclude from translation. Defaults to **Final**.
    - **Upload type**: **Match names** (`MATCH_NAMES`, default) replaces an existing source file with the same name. **No match** (`NO_MATCH`) adds a new file and renames it if the name already exists.
    - **Tag IDs**: Apply tags to all uploaded files.
    - **Metadata in JSON format**: Attach JSON metadata to all uploaded files.
    - **Reanalyse project**: Choose whether to reanalyze the project after upload. Defaults to **No** (`NO`).
- **Copy segment statuses to translation file** Copy segment statuses from a reviewed full interoperable XLIFF (**Target file**) into the mapped offline XLIFF (**Translation file**) returned by **Download translated interoperable file**. Returns the updated translation file without uploading it. Preserves translations, native XTM IDs, inline tags, and metadata. Matches by original file/unit/segment references; segments without IDs use their original position within the unit. Split XTM segments receive the original segment's status. Extra full-file strings are allowed; missing or ambiguous references and unsupported states cause an error. Missing status removes the offline target's `state`; `initial` becomes `new`, `translated` stays `translated`, `reviewed` becomes `signed-off`, and `final` stays `final`.
- **Upload reference file** Upload a reference file to a project.
    Advanced settings:
    - **Override file name**: Use a custom name for the uploaded file.
- **Upload translation file** Upload a translation file to a project and wait for processing to finish.
    Advanced settings:
    - **File name overwrite**: Use a custom file name for the uploaded translation.
    - **Segment status approving**: Control how segment statuses are updated.
    - **Enable autopopulation?**: Enable or disable autopopulation during import.
    - **Workflow step name**: Specify the workflow step when autopopulation is disabled.
    - **Lock segments by state**: Lock segments matching the selected states, for example **Reviewed** and **Final** after copying reviewed statuses.
    - **Mark segments as not completed by state**: Mark segments matching the selected states as not completed and set all other segments as completed.
- **Upload translation file in background** Start a background process of uploading a translation file to a project. 
Use the 'On background translation file upload finished (polling)' event to monitor the upload status.

### Translation memories

- **Generate TM file** Generate a translation memory file.
    Advanced settings:
    - **Project ID**: Generate the file from a specific project.
    - **Source language**: Limit the file to a source language.
    - **Output file type**: Choose the generated file type.
- **Download TM file** Download a generated translation memory file.
- **Import TM file** Import a translation memory file.
    Advanced settings:
    - **TM status**: Set the status assigned during import.
    - **TM status import type**: Choose how TM status values are imported.
    - **Whitespaces formatting type**: Choose how whitespace formatting is handled.
    - **Alt-Trans elements import**: Choose how alt-trans elements are imported.
    - **Segments import type**: Choose how segments are imported.
    - **Bilingual terminology action**: Choose how bilingual terminology is handled.
    - **Tag group IDs**: Assign imported entries to a tag group.
    - **Tag IDs**: Assign tags within the selected tag group.
- **Generate TMX for tagging** Generates a TMX file from a quality-scored XLIFF file (e.g. produced by TAUS background check). Only segments whose quality score is equal to or above the threshold embedded in the file are included. Each translation unit in the output carries a tag so that XTM can identify and treat these segments differently when importing into translation memory.
    Advanced settings:
    - **Tag to assign**: The tag value written into each `<tu>`. Defaults to `auto_approved`.
    - **Tag group**: The tag group name used as the `<prop type>` attribute. Defaults to `QE`.

### Customers

- **Search customers** Search customers.
- **Create customer** Create a customer.
    Advanced settings:
    - **Nickname**: Set a nickname for the customer.
    - **TM and Terminology only**: Limit the customer to translation memory and terminology resources.
    - **Project watchers IDs**: Add project watchers.
- **Get customer** Get details for a customer.
- **Update customer** Update a customer.
    Advanced settings:
    - **Vat number**: Set the VAT number.
- **Delete customer** Delete a customer.

### Glossaries

- **Export glossary** Export a glossary.
    Advanced settings:
    - **Main language**: Set the main language for the export.
    - **Translation languages**: Limit the export to selected translation languages.
    - **Columns to export**: Choose which glossary columns to include.
    - **Domain**: Limit the export to a domain.
    - **All languages**: Include all available languages in the export.
- **Import glossary** Import a glossary.
    Advanced settings:
    - **Purge terms**: Remove existing terms before importing.
    - **Add to existing terms**: Add imported content to existing terms.

### Workflows

- **Update due dates** Set one date using **Project ID**, **Type**, and **Date**. Dates use UTC.
    - **Type**: Project due date, Preprocessing due date, Workflow start date, Workflow due date, Step due date, Job due date, or Target language due date.
    - **Target identifier**: Required for a step (reference name, such as `correct1`), job (numeric ID), or target language (code, such as `fr_FR`). Leave empty for project, preprocessing, and workflow dates.
    - Project due dates also update all jobs' last workflow steps. Job and target language due dates update their corresponding last workflow steps. Step dates apply to the named step across the project.
    - Each call sets one date; clearing dates is not supported.
    - Workflow start date must be strictly earlier than the preprocessing due date when that date is set. XTM rejects equal or later start dates with `Incorrect parameters were passed: date.`
- **Search workflows** Search workflows.
- **Search workflow steps** Search workflow steps.
- **Get workflow by ID** Get workflow details by ID.
- **Assign to workflow** Assign users to workflow steps in a project.
    Advanced settings:
    - **Type of user on a project**: Choose the user type to assign.
    - **Languages**: Limit the assignment to specific languages.
    - **Step names**: Limit the assignment to specific workflow steps.
    - **Bundle IDs**: Limit the assignment to specific bundles.
- **Move jobs to next workflow step** Move selected jobs to the next workflow step.
    Advanced settings:
    - **Email notify**: Choose whether to send email notifications.
    - **Current workflow step**: Only move jobs that are currently in the selected workflow step.
- **Start workflow in project** Start workflow steps for jobs in a project.

### Users

- **Search users** Search users.
- **Get user** Get details for a user.

### Project templates

- **Create project template** Create a project template from a source project.
    Advanced settings:
    - **Customer ID**: Set the customer when creating a customer template.
- **Search project templates** Search project templates.

### Templates

- **Get template by ID** Get template details by ID.

### Subject matters

- **Search subject matters** Search subject matters.

### System

- **Get system** Get system details.

## Events

> Note: XTM uses callback URLs that can only be set at the time of project creation, this means that only projects that have been created through Blackbird will work with non-polling Events. To trigger Birds based on Events regarding projects that were not created via Blackbird, use a [polling trigger](https://docs.blackbird.io/concepts/triggers/#polling) - identified below as **polling**.

### Project activity

- **On workflow transition** Triggers when jobs move into active workflow steps or finish a selected step.
    Advanced settings:
    - **Project ID**: Limit the event to a specific project.
    - **Project name contains**: Limit the event to projects whose name contains this text.
    - **Customer name contains**: Limit the event to projects whose customer name contains this text.
    - **Customer ID**: Limit the event to a specific customer.
    - **Workflow step**: Limit the event to the selected workflow step.
    - **Trigger when workflow step is finished**: Match the selected step when it finishes instead of when it becomes active or is reopened. Defaults to off.
- **On workflow transition (manual)** Triggers when jobs move into active workflow steps or finish a selected step.
    Advanced settings:
    - Supports the same filters as **On workflow transition**.
- **On analysis finished** Triggers when project analysis is finished.
- **On job finished** Triggers when a job is finished.
    Advanced settings:
    - **Job ID**: Limit the event to a specific job.
- **On project created** Triggers when a project is created.
- **On project accepted** Triggers when a project is accepted.
- **On project finished** Triggers when a project is finished.
- **On invoice status changed** Triggers when an invoice status changes.
    Advanced settings:
    - **Invoice ID**: Limit the event to a specific invoice.
- **On projects created (polling)** Triggers when new projects are created.
- **On projects updated (polling)** Triggers when projects are updated.
- **On projects finished (polling)** Triggers when projects are finished.
- **On project status changed (polling)** Triggers when a project's status changes.
    Advanced settings:
    - **Project status**: Trigger only when the project changes to the selected status.
- **On analysis finished (polling)** Triggers when project analysis is finished.
- **On workflow transition (polling)** Triggers when new jobs appear in the selected workflow steps.
    Advanced settings:
    - **Customer IDs**: Monitor active projects for the selected customers.
    - **Project IDs**: Monitor the selected active projects.
- **On workflow steps completed (polling)** Triggers once when every job in an active project has finished the required **Workflow step**. Cancelled and deleted jobs are excluded; empty groups, jobs in error, and jobs missing the step do not trigger.
    Advanced settings:
    - **Project IDs**: Monitor the selected active projects. Leave empty to monitor all active projects.
    - **Project name contains**: Only monitor projects whose names contain this text (case-sensitive).
    - **Completion scope**: Defaults to **Entire project**. Select **Each target language** to start a separate Flight when all jobs for that language finish the step.
    - The first poll establishes a baseline without starting Flights. Subsequent polls remember handled completions, so an unchanged completed group does not trigger again. A group can trigger again after a poll observes it incomplete and then complete. Reopening and finishing entirely between polls is not detected.
- **On workflow steps completed in a single flight (polling)** Same detection logic and advanced settings as **On workflow steps completed (polling)**, but starts only one Flight per poll that contains the list of all steps completed since the previous poll (**Completed steps**, **Completed steps count**) instead of a separate Flight for each one.
    - Completion history retains only active projects matching the filters. Projects removed from the results are forgotten and can trigger again when they return. Changing the event settings establishes a new baseline.
    - Each Flight receives **Project ID**, **Workflow step**, **Target language** (for language scope), and **Job IDs** for the completed group. Up to 100 groups trigger per poll. Overflow payloads are saved in memory and returned on subsequent polls even if their projects disappear or their statuses change.
    - Status requests stop at the Flight limit and resume from the next unscanned project on a later poll. Project listings are still checked to clean up completion history. A failed project status check preserves that project's previous state for retry and does not block other projects.
- **On background translation file upload finished (polling)** Triggers when a translation file is finished uploading.

> Note: "On workflow transition" and "On workflow transition (manual)" events have to add numbers without spaces when filtering by workflow step. For example, when step in XTM project workflow is named "Translate 1" then filter value should be "Translate1". This filter is not case-sensitive.

## Missing features

The current implementation covers the basic actions. However, in the future we can also support:

- Project analytics
- Custom fields
- Jobs
- External users

Let us know if you're interested!

## Feedback

Feedback to our implementation of XTM is always very welcome. Reach out to us using the [established channels](https://www.blackbird.io/) or create an issue.

<!-- end docs -->
