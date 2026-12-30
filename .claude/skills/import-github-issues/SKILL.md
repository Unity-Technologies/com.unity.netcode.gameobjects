---
name: import-github-issues
description: Import GitHub issues labelled `stat:import` on Unity-Technologies/com.unity.netcode.gameobjects into UUM Jira bugs (or MTT tasks when asked), then relabel them `stat:imported`. Use when asked to import, sync, copy or move GitHub issues into Jira/UUM/MTT, to process the `stat:import` queue, or to import a specific GitHub issue number.
---

# Import GitHub issues into UUM

Each GitHub issue labelled `stat:import` becomes a UUM **Bug**. Its label then changes to `stat:imported`.

- Repo: `Unity-Technologies/com.unity.netcode.gameobjects`
- Jira site (cloudId): `unitycorp.atlassian.net`
- Jira calls go through the Atlassian MCP server. If it isn't connected, stop and tell the user.

## 1. Find the issues

```bash
gh issue list -R Unity-Technologies/com.unity.netcode.gameobjects --label stat:import --state open --json number,title,url --limit 100
```

- If the user named issue numbers, import only those, whatever their labels.
- If no issues come back, say so and stop.

## 2. For each issue

### a. Skip issues that already exist in Jira

Run `searchJiraIssuesUsingJql` with:

```
project in (UUM, MTT) AND summary ~ "\"GH-<n>\""
```

If it finds a match, don't create anything. Go to step **d** to swap the label, and record the existing key. This makes it safe to re-run after a partial failure.

### b. Read the issue

```bash
gh issue view <n> -R Unity-Technologies/com.unity.netcode.gameobjects --json number,title,body,url,comments
```

### b2. Find the affected versions

Look for the versions of Netcode for GameObjects that the bug affects. Search the issue body and every comment's `body`. Count these:
- the bug template's `- Netcode Version: x.y.z` line;
- a version given with the package's name in prose, for example `NGO 2.13.1`, `Netcode for GameObjects 1.12.0` or `com.unity.netcode.gameobjects@2.4.0`.

Ignore:
- template placeholders such as `[e.g. 1.0.0-pre.6]`;
- Unity Editor versions such as `6000.3.1f1` or `2022.3`;
- versions of other packages, such as Transport;
- versions that a comment says are *not* affected, or that only contain a fix.

Keep only `x.y.z` (with a `-pre.N` suffix if there is one), and remove duplicates. If you find none, leave the field out and skip the rest of this step.

Resolve each version `<v>` to a Package Version object for `customfield_10619`:
1. Run `searchJiraIssuesUsingJql` (maxResults 20) with
   `project = UUM AND "Affects Versions (Insight)" in aqlFunction("objectType = \"Package Version\" AND Label = \"<v>\" AND Package.Label like \"Netcode for GameObjects\"")`.
2. Collect the distinct `objectId`s in the results' `customfield_10619`. For each one, call `getJiraIssue` on a result that contains it, with `expand` `customfield_10619.cmdb.label`. Keep the ids whose `label` is exactly `<v>`.
3. If exactly one id remains, use it. If none or several remain, ask the user. For example, 2.13.3 maps to both `6223306` and `6226447`. List each candidate id with an example issue key, and offer "leave it empty". Don't guess.

Searching Assets directly needs the `read_assets` permission, which the connector doesn't have. That is why the lookup goes through issues.

### c. Create the Jira bug

Call `executeWrite` with name `createJiraIssue` and cloudId `unitycorp.atlassian.net`. If that call returns an input error, fix the inputs as its guidance says. Call `discover` only if the name itself is rejected.

Fields (no prompting; these defaults are fixed):

| Field | Value |
|---|---|
| project | `UUM` |
| issuetype | `Bug` (id `10117`) |
| summary | `[GH-<n>] <title>` |
| description (Markdown) | see **Description format** below |
| `customfield_10289` Customer Name | `github` |
| `customfield_10273` Regression | `{"id": "10177"}` (No) |
| `customfield_10286` Public Issue | `{"id": "10810"}` (No) |
| `customfield_10310` Bug Severity | `{"id": "10778"}` (3 = Secondary functionality broken) |
| `customfield_10332` User Prevalence | `{"id": "10741"}` (3 = Affects some, but not majority) |
| `customfield_10352` Platform Importance | `{"id": "10755"}` (1 = Cross-Platform) |
| `customfield_10311` Team (Insight) | `[{"workspaceId": "70c7a865-a5c0-4df5-b88d-b45ba389df95", "id": "70c7a865-a5c0-4df5-b88d-b45ba389df95:6302329", "objectId": "6302329"}]` |
| `customfield_10333` Context (Insight) | `[{"workspaceId": "70c7a865-a5c0-4df5-b88d-b45ba389df95", "id": "70c7a865-a5c0-4df5-b88d-b45ba389df95:6178893", "objectId": "6178893"}]` |
| `customfield_10619` Affects Versions (Insight) | Only if step **b2** resolved at least one version: one `{"workspaceId": "70c7a865-a5c0-4df5-b88d-b45ba389df95", "id": "70c7a865-a5c0-4df5-b88d-b45ba389df95:<objectId>", "objectId": "<objectId>"}` per version |

#### Description format

The issue URL as a level-3 heading, a blank line, then the issue's `body` from step **b** copied verbatim (no summarizing, reformatting, or added sections):

```
### https://github.com/Unity-Technologies/com.unity.netcode.gameobjects/issues/<n>

<issue body, unchanged>
```

If the body is empty, the description is just the heading line.

Leave reporter as the caller. Leave assignee unset.

If Jira rejects the Insight value shape, retry once with only `{"objectId": ...}` (or the form the error asks for). If any other validation fails, run `getJiraIssueTypeMetaWithFields` (projectIdOrKey `UUM`, issueTypeId `10117`) to see what is now required. Report the error for that issue and move on to the next one. Don't invent field values.

### d. Swap the label (only after the Jira issue exists)

```bash
gh issue edit <n> -R Unity-Technologies/com.unity.netcode.gameobjects --add-label stat:imported --remove-label stat:import
```

Don't comment on the GitHub issue. UUM is internal.

## 3. Report

End with one table row per issue: GitHub link, Jira link (`https://unitycorp.atlassian.net/browse/<KEY>`), affected versions set (or "none found" / "left empty"), and result (created / already existed / failed + reason).

## Importing as a task

Always create a UUM Bug, unless the user explicitly asks to import as a task. UUM has no Task type, so a task goes to the **MTT** project (Multiplayer Technology) under the Unity Netcode team. In step **c**, use these fields instead of the table:

| Field | Value |
|---|---|
| project | `MTT` |
| issuetype | `Task` (id `10072`) |
| summary | `[GH-<n>] <title>` |
| description (Markdown) | same as for a Bug |
| `customfield_10311` Team (Insight) | same Unity Netcode object as above (`...:6302329`) |
| `customfield_10275` Task Type | `{"id": "10163"}` (Engineering) |

None of the UUM bug-only fields (Regression, Severity, Prevalence, Platform Importance, Public Issue, Customer Name, Affects Versions) apply, so skip step **b2**. If MTT rejects a field, run `getJiraIssueTypeMetaWithFields` (projectIdOrKey `MTT`, issueTypeId `10072`) to see what it expects.

For the duplicate check in step **a**, search both projects: `project in (UUM, MTT) AND summary ~ "\"GH-<n>\""`.

If the user asks for any type other than Bug or Task, stop and ask which project and type to use.
