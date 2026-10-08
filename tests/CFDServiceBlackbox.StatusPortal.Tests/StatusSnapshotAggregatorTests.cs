using CFDServiceBlackbox.StatusPortal;
using System.Text.Json;
using Xunit;

namespace CFDServiceBlackbox.StatusPortal.Tests;

public sealed class StatusSnapshotAggregatorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-09-07T01:00:00Z");

    [Fact]
    public void Complete_verified_fresh_round_is_healthy()
    {
        var overview = Aggregate(Source(Round("mon_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "PASSED", "VERIFIED")));

        Assert.Equal(PublicStatusState.HEALTHY, overview.State);
        Assert.Equal(8, overview.CoveredChecks);
        Assert.Equal(1, overview.RecentPassedRounds);
        Assert.True(overview.EnvironmentReady);
        Assert.True(overview.EvidenceHealthy);
        Assert.All(overview.Checks, check => Assert.Equal(PublicStatusState.HEALTHY, check.State));
        Assert.Equal(DateTimeOffset.Parse("2026-09-07T02:30:00Z"), overview.ValidUntilUtc);
    }

    [Fact]
    public void Historical_ai_v2_run_keeps_its_step_detail_readable()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.ai-command-orchestration.v2",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(-2),
            EndedAtUtc = Now.AddMinutes(-1),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var detail = Aggregate(Source([run])).Checks.Single(check => check.Key == "ai-session");

        Assert.Equal(PublicStatusState.HEALTHY, detail.State);
        Assert.Contains(detail.Steps, step => step.Name == "AI 只读命令编排");
    }

    [Fact]
    public void Latest_scheduled_plan_is_projected_into_the_shared_overview()
    {
        var scheduled = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.acceptance-suite.v2",
            State = "PASSED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" },
                new RunnerStepSource { CaseId = "F3-P003-AGENT-STATE", State = "PASSED" },
                new RunnerStepSource { CaseId = "R1-P006-COMPAT-PAGE", State = "PASSED" },
                new RunnerStepSource { CaseId = "E3-P010-STATUS", State = "PASSED" },
                new RunnerStepSource { CaseId = "C3-P012-EXECUTE", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "SCHEDULED",
                ScheduleId = "automated-suite-v1"
            }
        };
        var ai = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.ai-command-orchestration.v1",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(-2),
            EndedAtUtc = Now.AddMinutes(-1),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var skill = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.revit-command-skill-package.v1",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(-4),
            EndedAtUtc = Now.AddMinutes(-3),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var source = Source([]) with { Runs = [scheduled, ai, skill] };
        var partialOverview = Aggregate(Source([scheduled]));
        var partialDay = partialOverview.HistoryDays.Single(day => day.TotalRuns > 0);
        Assert.Equal(PublicStatusState.ATTENTION, partialDay.State);
        Assert.Equal(1, partialDay.TotalRuns);
        Assert.Equal(0, partialDay.HealthyRuns);
        Assert.Equal(1, partialDay.AttentionRuns);
        Assert.Equal(0, partialDay.UnknownRuns);

        var projected = Aggregate(source).ScheduledPlan!;

        Assert.Equal(PublicStatusState.HEALTHY, projected.State);
        Assert.True(projected.EvidenceVerified);
        Assert.Equal("运行终态 PASSED，证据 VERIFIED。", projected.Summary);
        Assert.Equal(Now.AddMinutes(1), projected.CheckedAtUtc);
        var overview = Aggregate(source);
        Assert.Equal(Now.AddMinutes(1), overview.LastCompleteCheckAtUtc);
        Assert.Equal(7, overview.CoveredChecks);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[0].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[1].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[3].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[4].State);
        Assert.Equal(PublicStatusState.ATTENTION, overview.Checks[5].State);
        Assert.Equal(PublicStatusState.UNKNOWN, overview.Checks[6].State);
        Assert.Equal(PublicStatusState.ATTENTION, overview.Checks[7].State);
        Assert.Equal("SCHEDULED_BATCH", overview.Checks[0].SourceKind);
        Assert.Equal("SCHEDULED_BATCH", overview.Checks[5].SourceKind);
        Assert.Equal("SCHEDULED_BATCH", overview.Checks[7].SourceKind);
        Assert.Contains("本轮定时批次未执行到本项", overview.Checks[5].Reason);
        Assert.Contains("本轮定时批次未执行到本项", overview.Checks[7].Reason);
        var recent = overview.RecentRounds[0];
        Assert.Equal(PublicStatusState.HEALTHY, recent.State);
        Assert.Equal(Now.AddMinutes(1), recent.CheckedAtUtc);
        Assert.Equal(5, recent.CoveredChecks);
        Assert.Equal(3, overview.RecentPassedRounds);
        Assert.Equal(3, overview.RecentRoundCount);
    }

    [Fact]
    public void Completed_failed_scheduled_run_is_the_latest_check_and_a_recent_record()
    {
        var scheduled = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.acceptance-suite.v2",
            State = "ERROR",
            StartedAtUtc = Now.AddMinutes(-6),
            EndedAtUtc = Now.AddMinutes(-5),
            DurationMs = 60_000,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "SCHEDULED",
                ScheduleId = "automated-suite-v1"
            }
        };
        var source = Source(Round("mon_99999999999999999999999999999999", "PASSED", "VERIFIED")) with
        {
            Runs = [.. Round("mon_99999999999999999999999999999999", "PASSED", "VERIFIED"), scheduled]
        };

        var overview = Aggregate(source);

        Assert.Equal(Now.AddMinutes(-5), overview.LastCompleteCheckAtUtc);
        Assert.Equal(2, overview.RecentRoundCount);
        Assert.Equal(1, overview.RecentPassedRounds);
        var recent = overview.RecentRounds[0];
        Assert.Equal(PublicStatusState.ATTENTION, recent.State);
        Assert.Equal(Now.AddMinutes(-5), recent.CheckedAtUtc);
        Assert.Equal(1, recent.CoveredChecks);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[1].RecentStates[0]);
    }

    [Fact]
    public void Newer_independent_result_wins_over_monitor_and_scheduled_results()
    {
        var scheduled = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.acceptance-suite.v2",
            State = "ERROR",
            StartedAtUtc = Now.AddMinutes(-20),
            EndedAtUtc = Now.AddMinutes(-19),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "ERROR" }],
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "SCHEDULED",
                ScheduleId = "automated-suite-v1"
            }
        };
        var direct = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.foundation.v3",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(-3),
            EndedAtUtc = Now.AddMinutes(-2),
            DurationMs = 60_000,
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var runs = Round("mon_77777777777777777777777777777777", "FAILED", "VERIFIED")
            .Concat([scheduled, direct])
            .ToArray();

        var overview = Aggregate(Source(runs));

        var serviceEntry = overview.Checks.Single(check => check.Key == "service-entry");
        Assert.Equal(PublicStatusState.HEALTHY, serviceEntry.State);
        Assert.Equal(Now.AddMinutes(-2), serviceEntry.CheckedAtUtc);
        Assert.Equal(PublicStatusState.HEALTHY, serviceEntry.RecentStates[0]);
        Assert.Equal(Now.AddMinutes(-2), overview.LastCompleteCheckAtUtc);
        var recent = overview.RecentRounds[0];
        Assert.Equal(PublicStatusState.HEALTHY, recent.State);
        Assert.Equal(1, recent.CoveredChecks);
        Assert.Equal(1, recent.TotalChecks);
    }

    [Fact]
    public void Manual_acceptance_suite_projects_one_batch_timestamp_to_component_checks()
    {
        var batchEnded = Now.AddMinutes(20);
        var acceptance = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.acceptance-suite.v2",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(19),
            EndedAtUtc = batchEnded,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" },
                new RunnerStepSource { CaseId = "F3-P003-AGENT-STATE", State = "PASSED" },
                new RunnerStepSource { CaseId = "R1-P006-COMPAT-PAGE", State = "PASSED" },
                new RunnerStepSource { CaseId = "F3-P003-AGENT-STATE", State = "PASSED" },
                new RunnerStepSource { CaseId = "E3-P010-STATUS", State = "PASSED" },
                new RunnerStepSource { CaseId = "C3-P012-EXECUTE", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var overview = Aggregate(Source(Round("mon_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "FAILED", "FAILED")
            .Concat([acceptance])));

        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[0].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[1].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[2].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[3].State);
        Assert.Equal(PublicStatusState.HEALTHY, overview.Checks[4].State);
        Assert.All(overview.Checks.Take(5), check => Assert.Equal(batchEnded, check.CheckedAtUtc));
        Assert.Equal(batchEnded, overview.LastCompleteCheckAtUtc);
    }

    [Fact]
    public void Full_check_suite_projects_one_timestamp_to_all_public_checks()
    {
        var batchEnded = Now.AddMinutes(30);
        var full = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "PASSED",
            StartedAtUtc = batchEnded.AddMinutes(-2),
            EndedAtUtc = batchEnded,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED", DurationMs = 101 },
                new RunnerStepSource { CaseId = "F3-P003-AGENT-STATE", State = "PASSED", DurationMs = 202 },
                new RunnerStepSource { CaseId = "R1-P006-COMPAT-PAGE", State = "PASSED", DurationMs = 303 },
                new RunnerStepSource { CaseId = "E3-P010-STATUS", State = "PASSED", DurationMs = 404 },
                new RunnerStepSource { CaseId = "CC1-FIRST", State = "PASSED", DurationMs = 505 },
                new RunnerStepSource { CaseId = "CC1-SECOND", State = "PASSED", DurationMs = 506 },
                new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = "PASSED", DurationMs = 606 },
                new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "PASSED", DurationMs = 707 },
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "PASSED", DurationMs = 808 }
            ],
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "SCHEDULED",
                ScheduleId = "automated-suite-v1"
            }
        };

        var overview = Aggregate(Source([full]));

        Assert.Equal(8, overview.CoveredChecks);
        Assert.All(overview.Checks, check =>
        {
            Assert.Equal(PublicStatusState.HEALTHY, check.State);
            Assert.Equal(batchEnded, check.CheckedAtUtc);
            Assert.Equal("SCHEDULED_BATCH", check.SourceKind);
        });
        Assert.Equal(303, overview.Checks[0].DurationMs);
        Assert.Equal(303, overview.Checks[1].DurationMs);
        Assert.Equal(202, overview.Checks[2].DurationMs);
        Assert.Equal(404, overview.Checks[3].DurationMs);
        Assert.Equal(1011, overview.Checks[4].DurationMs);
        Assert.Equal(808, overview.Checks[5].DurationMs);
        Assert.Equal(606, overview.Checks[6].DurationMs);
        Assert.Equal(707, overview.Checks[7].DurationMs);
    }

    [Fact]
    public void Failed_full_check_keeps_healthy_component_cards_healthy()
    {
        var batchEnded = Now.AddMinutes(30);
        var full = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "FAILED",
            StartedAtUtc = batchEnded.AddMinutes(-2),
            EndedAtUtc = batchEnded,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = "PASSED" },
                new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "PASSED" },
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "FAILED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var overview = Aggregate(Source([full]));

        Assert.Equal(PublicStatusState.HEALTHY,
            overview.Checks.Single(check => check.Key == "ai-service-connectivity").State);
        Assert.Equal(PublicStatusState.HEALTHY,
            overview.Checks.Single(check => check.Key == "skill-package").State);
        Assert.Equal(PublicStatusState.ATTENTION,
            overview.Checks.Single(check => check.Key == "ai-session").State);
    }

    [Fact]
    public void Ai_connectivity_projects_each_model_and_does_not_hide_a_failed_model()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.ai-service-connectivity.v1",
            State = "FAILED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-SOL", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-TERRA", State = "FAILED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-LUNA", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-ASTRA", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-SOL", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-LUNA", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-1-SOL", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-DEEPSEEK", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var check = Aggregate(Source([run])).Checks.Single(item => item.Key == "ai-service-connectivity");
        Assert.Equal(PublicStatusState.ATTENTION, check.State);
        Assert.Equal(
            ["AI 服务连通性 · GPT-5.6 Sol", "AI 服务连通性 · GPT-5.6 Terra", "AI 服务连通性 · GPT-5.6 Luna",
              "AI 服务连通性 · GPT-6 Astra", "AI 服务连通性 · GPT-6 Sol", "AI 服务连通性 · GPT-6 Luna",
              "AI 服务连通性 · GPT-6.1 Sol",
             "AI 服务连通性 · DeepSeek V4.1 Flash"],
            check.Steps.Where(step => step.Name != "证据校验").Select(step => step.Name).ToArray());
        Assert.Equal(PublicStatusState.ATTENTION, check.Steps.Single(step => step.Name.EndsWith("Terra", StringComparison.Ordinal)).State);
        Assert.Equal(PublicStatusState.UNKNOWN,
            check.Steps.Single(step => step.Name == "AI 服务连通性 · GPT-5.6 Luna").State);
        Assert.Equal(PublicStatusState.UNKNOWN,
            check.Steps.Single(step => step.Name == "AI 服务连通性 · GPT-6 Astra").State);
        Assert.Equal(PublicStatusState.UNKNOWN,
            check.Steps.Single(step => step.Name == "AI 服务连通性 · GPT-6 Sol").State);
        Assert.Equal(PublicStatusState.UNKNOWN,
            check.Steps.Single(step => step.Name == "AI 服务连通性 · GPT-6 Luna").State);
        Assert.Equal(PublicStatusState.UNKNOWN,
            check.Steps.Single(step => step.Name == "AI 服务连通性 · GPT-6.1 Sol").State);
        Assert.Equal(PublicStatusState.UNKNOWN,
            check.Steps.Single(step => step.Name == "AI 服务连通性 · DeepSeek V4.1 Flash").State);
        Assert.Equal(["gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.6-luna", "gpt-6-astra", "gpt-6-sol", "gpt-6-luna", "gpt-6.1-sol", "deepseek-chat"],
             check.Models!.Select(model => model.Key).ToArray());
        Assert.Equal([PublicStatusState.HEALTHY, PublicStatusState.ATTENTION, PublicStatusState.UNKNOWN,
                PublicStatusState.UNKNOWN, PublicStatusState.UNKNOWN, PublicStatusState.UNKNOWN,
                PublicStatusState.UNKNOWN, PublicStatusState.UNKNOWN],
            check.Models!.Select(model => model.State).ToArray());
        var history = Assert.Single(Aggregate(Source([run])).HistoryRuns,
            item => item.Checks.Any(item => item.Key == "ai-service-connectivity"));
        Assert.Equal(check.Models!.Select(model => model.State),
            history.Checks.Single(item => item.Key == "ai-service-connectivity").Models!.Select(model => model.State));
        var publicJson = System.Text.Json.JsonSerializer.Serialize(Aggregate(Source([run])));
        Assert.Contains("gpt-6-astra", publicJson, StringComparison.Ordinal);
        Assert.DoesNotContain("AI-P021-GPT-6-ASTRA", publicJson, StringComparison.Ordinal);
        Assert.DoesNotContain("case_id", publicJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ai_upstream_503_is_explained_without_turning_the_failure_into_unknown()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.ai-service-connectivity.v1",
            State = "FAILED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource
                {
                    CaseId = "AI-P021-DEEPSEEK",
                    State = "FAILED",
                    HttpStatus = 503,
                    ObservedCode = "AI_RESPONSES_HTTP_INVALID",
                    Assertions =
                    [
                        new RunnerAssertionSource { Name = "http_status_200", Passed = false },
                        new RunnerAssertionSource { Name = "content_type_json", Passed = true }
                    ]
                }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var check = Aggregate(Source([run])).Checks.Single(item => item.Key == "ai-service-connectivity");
        var deepSeek = check.Steps.Single(item => item.Name == "AI 服务连通性 · DeepSeek V4.1 Flash");

        Assert.Equal(PublicStatusState.ATTENTION, deepSeek.State);
        Assert.Equal("AI 上游暂不可用（HTTP 503），本轮未形成模型结果。", deepSeek.Explanation);
        Assert.Contains(deepSeek.Assertions, item => item.Label == "HTTP 成功响应" && item.State == PublicStatusState.ATTENTION);
    }

    [Fact]
    public void Ai_model_history_keeps_legacy_missing_models_unknown_and_requires_verified_evidence()
    {
        RunnerRunSource OldRun(DateTimeOffset at, string integrity) => new()
        {
            ScenarioId = "service.blackbox.ai-service-connectivity.v1",
            State = "PASSED",
            StartedAtUtc = at,
            EndedAtUtc = at.AddMinutes(1),
            EvidenceIntegrity = integrity,
            Steps = [new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var overview = Aggregate(Source([OldRun(Now.AddDays(-1), "VERIFIED"), OldRun(Now, "FAILED")]));
        var history = overview.HistoryRuns
            .Where(run => run.Checks.Any(check => check.Key == "ai-service-connectivity"))
            .ToArray();

        Assert.Equal(2, history.Length);
        var newest = history[0].Checks.Single(check => check.Key == "ai-service-connectivity").Models!;
        Assert.All(newest, model => Assert.Equal(PublicStatusState.UNKNOWN, model.State));
        Assert.All(newest.Skip(1), model => Assert.Equal(PublicStatusState.UNKNOWN, model.State));
        var currentCheck = overview.Checks.Single(check => check.Key == "ai-service-connectivity");
        Assert.Equal(PublicStatusState.HEALTHY,
            currentCheck.Steps.Single(step => step.Name.EndsWith("GPT-5.5", StringComparison.Ordinal)).State);
        var older = history[1].Checks.Single(check => check.Key == "ai-service-connectivity").Models!;
        Assert.All(older, model => Assert.Equal(PublicStatusState.UNKNOWN, model.State));
    }

    [Fact]
    public void Full_check_blocked_before_skill_package_keeps_batch_timestamp_and_requires_attention()
    {
        var batchEnded = Now.AddMinutes(30);
        var full = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "INCONCLUSIVE",
            StartedAtUtc = batchEnded.AddMinutes(-2),
            EndedAtUtc = batchEnded,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = "INCONCLUSIVE", ObservedCode = "TARGET_TIMEOUT" },
                new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "BLOCKED", ObservedCode = "PREVIOUS_RESULT_UNKNOWN" },
                new RunnerStepSource { CaseId = "R2-P020-METHOD-GET", State = "BLOCKED", ObservedCode = "PREVIOUS_STAGE_NOT_PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var independentSkill = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.revit-command-skill-package.v1",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(10),
            EndedAtUtc = Now.AddMinutes(11),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var overview = Aggregate(Source([full, independentSkill]));
        var skill = overview.Checks.Single(check => check.Key == "skill-package");

        Assert.Equal(PublicStatusState.ATTENTION, skill.State);
        Assert.Equal("MANUAL_BATCH", skill.SourceKind);
        Assert.Equal(batchEnded, skill.CheckedAtUtc);
        Assert.Contains("本次一键测试未执行到本项", skill.Reason);
        Assert.Null(skill.DurationMs);
    }

    [Fact]
    public void Newer_manual_full_check_keeps_command_isolation_on_batch_timestamp_when_blocked()
    {
        var batchEnded = Now.AddMinutes(30);
        var full = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "FAILED",
            StartedAtUtc = batchEnded.AddMinutes(-2),
            EndedAtUtc = batchEnded,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "R1-P006-COMPAT-PAGE", State = "FAILED" },
                new RunnerStepSource { CaseId = "CC1-PRE-STATUS", State = "BLOCKED", ObservedCode = "PREVIOUS_RESULT_UNKNOWN" },
                new RunnerStepSource { CaseId = "CC1-PRE-REGISTRY", State = "BLOCKED", ObservedCode = "PREVIOUS_RESULT_UNKNOWN" },
                new RunnerStepSource { CaseId = "CC1-FIRST", State = "BLOCKED", ObservedCode = "PREVIOUS_RESULT_UNKNOWN" },
                new RunnerStepSource { CaseId = "CC1-SECOND", State = "BLOCKED", ObservedCode = "PREVIOUS_RESULT_UNKNOWN" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var independent = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.command-concurrency.v1",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(10),
            EndedAtUtc = Now.AddMinutes(11),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "CC1-PRE-STATUS", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-PRE-REGISTRY", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-FIRST", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-SECOND", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var commandIsolation = Aggregate(Source([full, independent])).Checks
            .Single(check => check.Key == "command-isolation");

        Assert.Equal(PublicStatusState.ATTENTION, commandIsolation.State);
        Assert.Equal("MANUAL_BATCH", commandIsolation.SourceKind);
        Assert.Equal(batchEnded, commandIsolation.CheckedAtUtc);
        Assert.Contains("本次一键测试未执行到本项", commandIsolation.Reason);
    }

    [Fact]
    public void Full_check_single_command_contract_does_not_override_parallel_command_result()
    {
        var full = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "FAILED",
            StartedAtUtc = Now.AddMinutes(20),
            EndedAtUtc = Now.AddMinutes(21),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "C3-P012-EXECUTE", State = "FAILED", ObservedCode = "CONTRACT_ASSERTION_FAILED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };
        var parallel = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.command-concurrency.v1",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(10),
            EndedAtUtc = Now.AddMinutes(11),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "CC1-PRE-STATUS", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-PRE-REGISTRY", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-FIRST", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-SECOND", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var commandIsolation = Aggregate(Source([full, parallel])).Checks.Single(check => check.Key == "command-isolation");

        Assert.Equal(PublicStatusState.HEALTHY, commandIsolation.State);
        Assert.Equal("INDEPENDENT_CHECK", commandIsolation.SourceKind);
        Assert.Equal(Now.AddMinutes(11), commandIsolation.CheckedAtUtc);
    }

    [Fact]
    public void Latest_uncovered_ai_and_skill_checks_follow_latest_batch_and_require_attention()
    {
        RunnerRunSource Scheduled(DateTimeOffset ended, string state, string stepState, string? code = null) => new()
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = state,
            StartedAtUtc = ended.AddMinutes(-1),
            EndedAtUtc = ended,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = stepState, ObservedCode = code },
                new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = stepState, ObservedCode = code }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };

        var latestBlockedBeforeAi = Scheduled(Now.AddMinutes(30), "INCONCLUSIVE", "BLOCKED", "PREVIOUS_RESULT_UNKNOWN");
        var priorPassed = Scheduled(Now.AddMinutes(20), "PASSED", "PASSED");
        var overview = Aggregate(Source([latestBlockedBeforeAi, priorPassed]));
        var ai = overview.Checks.Single(check => check.Key == "ai-session");
        var skill = overview.Checks.Single(check => check.Key == "skill-package");

        Assert.Equal(PublicStatusState.ATTENTION, ai.State);
        Assert.Equal(Now.AddMinutes(30), ai.CheckedAtUtc);
        Assert.Equal("SCHEDULED_BATCH", ai.SourceKind);
        Assert.Contains("本轮定时批次未执行到本项", ai.Reason);
        Assert.Null(ai.DurationMs);
        Assert.Equal(PublicStatusState.ATTENTION, skill.State);
        Assert.Equal(Now.AddMinutes(30), skill.CheckedAtUtc);
        Assert.Equal("SCHEDULED_BATCH", skill.SourceKind);
        Assert.Null(skill.DurationMs);
        var aiHistoryDay = ai.HistoryDays.Single(day => day.Date == "2026-09-07");
        var skillHistoryDay = skill.HistoryDays.Single(day => day.Date == "2026-09-07");
        Assert.Equal(PublicStatusState.ATTENTION, aiHistoryDay.State);
        Assert.Equal(PublicStatusState.ATTENTION, skillHistoryDay.State);
        Assert.Equal(1, aiHistoryDay.AttentionRuns);
        Assert.Equal(1, skillHistoryDay.AttentionRuns);
    }

    [Fact]
    public void Full_check_suite_does_not_fall_back_to_batch_duration_when_step_duration_is_missing()
    {
        var full = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "PASSED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddSeconds(40),
            DurationMs = 40_000,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED", DurationMs = null },
                new RunnerStepSource { CaseId = "R1-P006-COMPAT-PAGE", State = "PASSED", DurationMs = 123 }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };

        var overview = Aggregate(Source([full]));

        Assert.Null(overview.Checks.Single(check => check.Key == "service-entry").DurationMs);
        Assert.Equal(123, overview.Checks.Single(check => check.Key == "install-update").DurationMs);
    }

    [Fact]
    public void Authenticated_browser_summary_is_projected_with_fixed_public_copy_and_boolean_facts()
    {
        var source = Source(Round("mon_a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1", "PASSED", "VERIFIED")) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "Pass",
                ObservedAtUtc = Now,
                TargetAccessed = true,
                ProfileConfigured = true,
                SessionState = "AUTHENTICATED",
                Surface = new RunnerAuthenticatedSurfaceSource
                {
                    UnauthenticatedGateChecked = true,
                    UnauthenticatedGatePassed = true,
                    AuthenticatedFloatingChecked = true,
                    AuthenticatedFloatingVisible = true
                },
                Identity = new RunnerAuthenticatedIdentitySource
                {
                    Authenticated = true,
                    AccountPresent = true,
                    DevicePresent = true
                },
                Ai = new RunnerAuthenticatedAiSource
                {
                    RequestSent = true,
                    SseStarted = true,
                    TerminalReceived = true,
                    ToolCallDetected = false,
                    ProviderOrKeyInputRequired = false,
                    ConversationRestored = true
                },
                FailureStage = null
            }
        };

        var projected = Aggregate(source).AuthenticatedBrowser!;

        Assert.Equal("Pass", projected.Result);
        Assert.Equal("AUTHENTICATED", projected.SessionState);
        Assert.True(projected.Identity.Authenticated);
        Assert.True(projected.Surface.UnauthenticatedGatePassed);
        Assert.True(projected.Surface.AuthenticatedFloatingVisible);
        Assert.True(projected.Ai.ConversationRestored);
        Assert.False(projected.Ai.ProviderOrKeyInputRequired);
        Assert.Equal("认证 Session 与固定文字 AI 流程满足脱敏监测合同。", projected.Summary);
    }

    [Theory]
    [InlineData(0, "HEALTHY", PublicStatusState.HEALTHY)]
    [InlineData(90, "ATTENTION", PublicStatusState.ATTENTION)]
    [InlineData(91, "HEALTHY", PublicStatusState.UNKNOWN)]
    [InlineData(-1, "HEALTHY", PublicStatusState.UNKNOWN)]
    [InlineData(0, "invalid-state", PublicStatusState.UNKNOWN)]
    public void Session_verification_keeps_its_own_time_and_cannot_turn_the_full_monitor_into_a_pass(int ageSeconds, string state, PublicStatusState expectedState)
    {
        var source = Source(Round("mon_a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1", "PASSED", "VERIFIED")) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "Re-authentication required",
                ObservedAtUtc = Now.AddHours(-1),
                TargetAccessed = true,
                ProfileConfigured = true,
                SessionState = "REAUTHENTICATION_REQUIRED",
                FailureStage = "认证监测证据",
                SessionVerification = new RunnerSessionVerificationSource { ObservedAtUtc = Now.AddSeconds(-ageSeconds), State = state }
            }
        };

        var projected = Aggregate(source).AuthenticatedBrowser!;

        Assert.Equal(expectedState, projected.SessionVerification!.State);
        Assert.Equal(Now.AddSeconds(-ageSeconds), projected.SessionVerification.ObservedAtUtc);
        Assert.Equal("Re-authentication required", projected.Result);
        Assert.False(projected.Ai.RequestSent);
    }

    [Fact]
    public void Authenticated_browser_pass_does_not_require_the_supplementary_floating_visibility_flag()
    {
        var source = Source([]) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "Pass",
                ObservedAtUtc = Now,
                TargetAccessed = true,
                ProfileConfigured = true,
                SessionState = "AUTHENTICATED",
                Surface = new RunnerAuthenticatedSurfaceSource
                {
                    AuthenticatedFloatingChecked = true,
                    AuthenticatedFloatingVisible = false
                },
                Identity = new RunnerAuthenticatedIdentitySource
                {
                    Authenticated = true,
                    AccountPresent = true,
                    DevicePresent = true
                },
                Ai = new RunnerAuthenticatedAiSource
                {
                    RequestSent = true,
                    SseStarted = true,
                    TerminalReceived = true,
                    ConversationRestored = true
                }
            }
        };

        var projected = Aggregate(source).AuthenticatedBrowser!;

        Assert.Equal("Pass", projected.Result);
        Assert.Equal("AUTHENTICATED", projected.SessionState);
        Assert.False(projected.Surface.AuthenticatedFloatingVisible);
        Assert.True(projected.Ai.ConversationRestored);
    }

    [Fact]
    public void Authenticated_browser_time_follows_the_latest_full_check_batch()
    {
        var batchEnded = Now.AddMinutes(30);
        var source = Source([
            new RunnerRunSource
            {
                ScenarioId = "service.blackbox.full-check-suite.v1",
                State = "PASSED",
                StartedAtUtc = batchEnded.AddMinutes(-2),
                EndedAtUtc = batchEnded,
                EvidenceIntegrity = "VERIFIED",
                Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }],
                Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
            }
        ]) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "Fail",
                ObservedAtUtc = Now,
                TargetAccessed = true,
                ProfileConfigured = true,
                SessionState = "AUTHENTICATED",
                Identity = new RunnerAuthenticatedIdentitySource
                {
                    Authenticated = true,
                    AccountPresent = true,
                    DevicePresent = true
                },
                Ai = new RunnerAuthenticatedAiSource
                {
                    RequestSent = true,
                    SseStarted = true,
                    TerminalReceived = true
                },
                FailureStage = "固定文字 AI"
            }
        };

        var projected = Aggregate(source).AuthenticatedBrowser!;

        Assert.Equal(batchEnded, projected.ObservedAtUtc);
        Assert.Equal("AUTHENTICATED", projected.SessionState);
    }

    [Fact]
    public void Later_standalone_browser_probe_does_not_desynchronize_full_batch_time()
    {
        var batchEnded = Now.AddMinutes(30);
        var laterProbe = batchEnded.AddMinutes(8);
        var source = Source([
            new RunnerRunSource
            {
                ScenarioId = "service.blackbox.full-check-suite.v1",
                State = "PASSED",
                StartedAtUtc = batchEnded.AddMinutes(-2),
                EndedAtUtc = batchEnded,
                EvidenceIntegrity = "VERIFIED",
                Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }],
                Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
            }
        ]) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "Fail",
                ObservedAtUtc = laterProbe,
                TargetAccessed = true,
                ProfileConfigured = true,
                SessionState = "AUTHENTICATED",
                Identity = new RunnerAuthenticatedIdentitySource
                {
                    Authenticated = true,
                    AccountPresent = true,
                    DevicePresent = true
                },
                Ai = new RunnerAuthenticatedAiSource
                {
                    RequestSent = true,
                    SseStarted = true,
                    TerminalReceived = true
                },
                FailureStage = "固定文字 AI"
            }
        };

        var projected = Aggregate(source).AuthenticatedBrowser!;

        Assert.Equal(batchEnded, projected.ObservedAtUtc);
    }

    [Fact]
    public void Scheduled_batch_without_authentication_observation_does_not_create_unknown_sso_history()
    {
        var scheduled = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "PASSED",
            StartedAtUtc = Now.AddMinutes(-1),
            EndedAtUtc = Now,
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "SCHEDULED",
                ScheduleId = "automated-suite-v1"
            }
        };

        var overview = Aggregate(Source([scheduled]));

        Assert.DoesNotContain(
            overview.HistoryRuns,
            run => run.Checks.Any(check => check.Key == "sso-authentication"));
    }

    [Fact]
    public void Unknown_authenticated_browser_values_fail_closed_without_exposing_source_text()
    {
        var source = Source([]) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "SECRET_RESULT",
                SessionState = "SECRET_SESSION",
                FailureStage = "SECRET_STAGE"
            }
        };

        var json = JsonSerializer.Serialize(Aggregate(source).AuthenticatedBrowser);

        Assert.Contains("\"result\":\"Fail\"", json, StringComparison.Ordinal);
        Assert.Contains("\"session_state\":\"ERROR\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Contradictory_authenticated_browser_pass_is_sanitized_and_never_projected_green()
    {
        var source = Source([]) with
        {
            AuthenticatedBrowser = new RunnerAuthenticatedBrowserSource
            {
                Result = "Pass",
                ObservedAtUtc = Now,
                TargetAccessed = false,
                ProfileConfigured = false,
                SessionState = "NOT_CHECKED"
            }
        };

        var projected = Aggregate(source).AuthenticatedBrowser!;

        Assert.Equal("Fail", projected.Result);
        Assert.Equal("ERROR", projected.SessionState);
        Assert.False(projected.Identity.Authenticated);
        Assert.False(projected.Ai.RequestSent);
        Assert.Equal("认证监测证据", projected.FailureStage);
    }

    [Fact]
    public void Running_round_without_failure_is_checking_and_preserves_missing_checks()
    {
        var runs = Round("mon_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "PASSED", "VERIFIED").Take(2).ToList();
        runs[1] = runs[1] with { State = "RUNNING", EndedAtUtc = null, EvidenceIntegrity = null };

        var overview = Aggregate(Source(runs));

        Assert.Equal(PublicStatusState.CHECKING, overview.State);
        Assert.Equal(2, overview.CoveredChecks);
        Assert.Equal(PublicStatusState.CHECKING, overview.Checks[6].State);
        Assert.Equal(PublicStatusState.CHECKING, overview.Checks[7].State);
        Assert.Equal("本轮尚未执行到此项。", overview.Checks[7].Reason);
    }

    [Fact]
    public void Component_history_keeps_a_known_result_visible_when_another_round_is_incomplete()
    {
        var runs = Round("mon_12121212121212121212121212121212", "PASSED", "VERIFIED")
            .Take(8)
            .Concat(Round("mon_34343434343434343434343434343434", "PASSED", "VERIFIED").Skip(1).Take(1));

        var overview = Aggregate(Source(runs));
        var latestDay = overview.Checks[0].HistoryDays.Single(day => day.TotalRuns == 2);

        Assert.Equal(PublicStatusState.ATTENTION, latestDay.State);
        Assert.Equal(1, latestDay.HealthyRuns);
        Assert.Equal(1, latestDay.UnknownRuns);
    }

    [Fact]
    public void Active_run_already_present_in_history_is_not_counted_twice()
    {
        var runs = Round("mon_bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", "PASSED", "VERIFIED").Take(2).ToList();
        runs[1] = runs[1] with
        {
            RunId = "run-active",
            State = "PENDING",
            EndedAtUtc = null,
            EvidenceIntegrity = null
        };
        var activeRun = runs[1] with
        {
            State = "RUNNING"
        };
        var source = Source(runs) with { ActiveRun = activeRun };

        var overview = Aggregate(source);

        Assert.Equal(PublicStatusState.CHECKING, overview.State);
        Assert.Equal(2, overview.CoveredChecks);
        Assert.Equal(PublicStatusState.CHECKING, overview.Checks[1].State);
    }

    [Fact]
    public void Active_full_check_projects_completed_components_without_waiting_for_the_batch()
    {
        var activeRun = new RunnerRunSource
        {
            RunId = "run-active-full-check",
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "RUNNING",
            StartedAtUtc = Now,
            EvidenceIntegrity = null,
            Steps =
            [
                new RunnerStepSource { CaseId = "CC1-PRE-STATUS", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-PRE-REGISTRY", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-FIRST", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-SECOND", State = "PASSED" },
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = "RUNNING" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var overview = Aggregate(Source([]) with { ActiveRun = activeRun });

        Assert.Equal(PublicStatusState.HEALTHY,
            overview.Checks.Single(check => check.Key == "command-isolation").State);
        Assert.Equal(PublicStatusState.HEALTHY,
            overview.Checks.Single(check => check.Key == "ai-session").State);
        var aiConnectivity = overview.Checks.Single(check => check.Key == "ai-service-connectivity");
        Assert.True(aiConnectivity.State == PublicStatusState.CHECKING,
            $"actual={aiConnectivity.State}; reason={aiConnectivity.Reason}; steps={string.Join(",", aiConnectivity.Steps.Select(step => $"{step.Name}:{step.State}"))}");
        Assert.Equal(PublicStatusState.CHECKING,
            overview.Checks.Single(check => check.Key == "skill-package").State);
    }

    [Fact]
    public void Active_full_check_keeps_a_partially_observed_component_checking()
    {
        var activeRun = new RunnerRunSource
        {
            RunId = "run-active-partial",
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "RUNNING",
            StartedAtUtc = Now,
            Steps = [new RunnerStepSource { CaseId = "CC1-FIRST", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var overview = Aggregate(Source([]) with { ActiveRun = activeRun });

        Assert.Equal(PublicStatusState.CHECKING,
            overview.Checks.Single(check => check.Key == "command-isolation").State);
    }

    [Fact]
    public void Active_full_check_projects_current_ai_models_after_the_fixed_set_is_complete()
    {
        var activeRun = new RunnerRunSource
        {
            RunId = "run-active-ai-complete",
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "RUNNING",
            StartedAtUtc = Now,
            Steps =
            [
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-SOL", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-TERRA", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-LUNA", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-ASTRA", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-SOL", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-LUNA", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-6-1-SOL", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-DEEPSEEK", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var overview = Aggregate(Source([]) with { ActiveRun = activeRun });

        Assert.Equal(PublicStatusState.HEALTHY,
            overview.Checks.Single(check => check.Key == "ai-service-connectivity").State);
    }

    [Fact]
    public void Expanded_release_component_waits_for_its_frozen_manifest_and_projects_safe_details()
    {
        string[] caseIds =
        [
            "R1-P006-SETUP-CANONICAL",
            "R1-HISTORY-REVIT-2-0-11-SETUP",
            "R1-HISTORY-REVIT-2-0-6-UPDATE",
            "R1-AUTOCAD-SETUP",
            "R1-P008-AUTOCAD-SETUP-POST",
            "R1-AUTOCAD-CHECK-UPGRADE"
        ];
        var activeRun = new RunnerRunSource
        {
            RunId = "run-expanded-release",
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "RUNNING",
            StartedAtUtc = Now,
            CaseIds = caseIds,
            Steps = caseIds.Take(3).Select(caseId => new RunnerStepSource { CaseId = caseId, State = "PASSED" }).ToArray(),
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var partial = Aggregate(Source([]) with { ActiveRun = activeRun });
        Assert.Equal(PublicStatusState.CHECKING,
            partial.Checks.Single(check => check.Key == "install-update").State);

        var completeRun = activeRun with
        {
            Steps = caseIds.Select(caseId => new RunnerStepSource { CaseId = caseId, State = "PASSED" }).ToArray()
        };
        var complete = Aggregate(Source([]) with { ActiveRun = completeRun });
        var release = complete.Checks.Single(check => check.Key == "install-update");
        Assert.Equal(PublicStatusState.HEALTHY, release.State);
        Assert.Contains(release.Steps, step => step.Name == "Revit 历史安装包保持不变");
        Assert.Contains(release.Steps, step => step.Name == "Revit 历史更新包保持不变");
        Assert.Contains(release.Steps, step => step.Name == "AutoCAD 正式安装包下载");
        Assert.Contains(release.Steps, step => step.Name == "AutoCAD 正式安装包下载：仅允许下载");
        Assert.Contains(release.Steps, step => step.Name == "AutoCAD 旧版更新可用");
        Assert.DoesNotContain(release.Steps, step => step.Name.Contains("R1-", StringComparison.Ordinal));
    }

    [Fact]
    public void Stop_on_failure_round_is_attention_and_marks_later_checks_not_run()
    {
        var runs = Round("mon_cccccccccccccccccccccccccccccccc", "PASSED", "VERIFIED").Take(3).ToList();
        runs[2] = runs[2] with { State = "FAILED" };

        var overview = Aggregate(Source(runs));

        Assert.Equal(PublicStatusState.ATTENTION, overview.State);
        Assert.Equal(PublicStatusState.UNKNOWN, overview.Checks[7].State);
        Assert.Equal("前序检查需要关注，本轮未继续执行。", overview.Checks[7].Reason);
    }

    [Fact]
    public void Passed_run_without_verified_evidence_requires_attention()
    {
        var runs = Round("mon_dddddddddddddddddddddddddddddddd", "PASSED", "VERIFIED").ToList();
        runs[4] = runs[4] with { EvidenceIntegrity = "FAILED" };

        var overview = Aggregate(Source(runs));

        Assert.Equal(PublicStatusState.ATTENTION, overview.State);
        Assert.False(overview.EvidenceHealthy);
        Assert.Equal("检查已结束，但证据完整性未通过验证。", overview.Checks[4].Reason);
    }

    [Fact]
    public void Freshness_expires_after_next_expected_occurrence_plus_grace()
    {
        var source = Source(Round("mon_eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee", "PASSED", "VERIFIED"));

        var overview = new StatusSnapshotAggregator(new FixedTimeProvider(
            DateTimeOffset.Parse("2026-09-07T02:30:01Z"))).Aggregate(source);

        Assert.Equal(PublicStatusState.UNKNOWN, overview.State);
        Assert.Equal(DateTimeOffset.Parse("2026-09-07T02:30:00Z"), overview.ValidUntilUtc);
        Assert.All(overview.HistoryDays, day => Assert.Equal(PublicStatusState.UNKNOWN, day.State));
        Assert.All(overview.Checks.SelectMany(check => check.HistoryDays), day => Assert.Equal(PublicStatusState.UNKNOWN, day.State));
    }

    [Fact]
    public void All_day_hourly_schedule_uses_the_minute_anchor_across_the_whole_day()
    {
        var source = Source(Round("mon_eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeef", "PASSED", "VERIFIED")) with
        {
            Schedules = [UsableSchedule() with
            {
                Cadence = "HOURLY",
                TimeLocal = "00:15",
                WindowStartLocal = "00:00",
                WindowEndLocal = "23:59"
            }]
        };

        var overview = new StatusSnapshotAggregator(new FixedTimeProvider(
            DateTimeOffset.Parse("2026-09-07T00:44:00Z"))).Aggregate(source);

        Assert.Equal(PublicStatusState.HEALTHY, overview.State);
        Assert.Equal(DateTimeOffset.Parse("2026-09-07T00:45:00Z"), overview.ValidUntilUtc);
    }

    [Fact]
    public void Missing_or_unusable_schedule_is_unknown()
    {
        var source = Source(Round("mon_ffffffffffffffffffffffffffffffff", "PASSED", "VERIFIED")) with
        {
            Schedules = []
        };

        var overview = Aggregate(source);

        Assert.Equal(PublicStatusState.UNKNOWN, overview.State);
        Assert.Null(overview.ValidUntilUtc);
    }

    [Fact]
    public void Disabled_execution_plan_still_supplies_the_expected_review_cadence()
    {
        var source = Source(Round("mon_f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0f0", "PASSED", "VERIFIED")) with
        {
            Schedules = [UsableSchedule() with { Enabled = false, State = "DISABLED" }]
        };

        var overview = Aggregate(source);

        Assert.Equal(PublicStatusState.HEALTHY, overview.State);
        Assert.NotNull(overview.ValidUntilUtc);
    }

    [Fact]
    public void Unknown_schedule_state_is_not_used_for_freshness()
    {
        var source = Source(Round("mon_f1f1f1f1f1f1f1f1f1f1f1f1f1f1f1f1", "PASSED", "VERIFIED")) with
        {
            Schedules = [UsableSchedule() with { State = "CORRUPT" }]
        };

        var overview = Aggregate(source);

        Assert.Equal(PublicStatusState.UNKNOWN, overview.State);
        Assert.Null(overview.ValidUntilUtc);
    }

    [Fact]
    public void Recent_display_limit_does_not_hide_the_latest_complete_round()
    {
        var complete = Round("mon_a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0", "PASSED", "VERIFIED");
        var partial = Enumerable.Range(1, 6).Select(index =>
            Round($"mon_b{index:D31}", "PASSED", "VERIFIED")[0] with
            {
                StartedAtUtc = Now.AddMinutes(-index),
                EndedAtUtc = Now.AddMinutes(-index).AddSeconds(10)
            });
        var source = Source(partial.Concat(complete));

        var overview = Aggregate(source);

        Assert.Equal(5, overview.RecentRoundCount);
        Assert.Equal(DateTimeOffset.Parse("2026-09-07T00:08:00Z"), overview.LastCompleteCheckAtUtc);
        Assert.Equal(DateTimeOffset.Parse("2026-09-07T02:30:00Z"), overview.ValidUntilUtc);
    }

    [Fact]
    public void Environment_gate_and_history_warning_require_attention()
    {
        var source = Source(Round("mon_0123456789abcdef0123456789abcdef", "PASSED", "VERIFIED")) with
        {
            Status = ReadyStatus() with { SkillPackageEnabled = false },
            HistoryWarningCount = 1
        };

        var overview = Aggregate(source);

        Assert.Equal(PublicStatusState.ATTENTION, overview.State);
        Assert.False(overview.EnvironmentReady);
        Assert.False(overview.EvidenceHealthy);
    }

    [Fact]
    public void Only_fixed_valid_monitor_suite_runs_are_used()
    {
        var runs = Round("mon_11111111111111111111111111111111", "PASSED", "VERIFIED").ToList();
        runs.Add(Round("mon_22222222222222222222222222222222", "PASSED", "VERIFIED")[0] with
        {
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "MANUAL",
                MonitorProfileId = "monitor-suite-v1",
                MonitorRequestId = "mon_22222222222222222222222222222222"
            }
        });

        var overview = Aggregate(Source(runs));

        Assert.Equal(8, overview.CoveredChecks);
        Assert.Equal(PublicStatusState.HEALTHY, overview.State);
    }

    [Fact]
    public void Operational_schedule_suspension_requires_attention()
    {
        var source = Source(Round("mon_33333333333333333333333333333333", "PASSED", "VERIFIED")) with
        {
            Metrics = ReadyMetrics() with { ScheduleSuspended = true }
        };

        Assert.Equal(PublicStatusState.ATTENTION, Aggregate(source).State);
    }

    [Fact]
    public void Known_steps_use_business_names_and_unknown_steps_are_not_exposed()
    {
        var runs = Round("mon_44444444444444444444444444444444", "PASSED", "VERIFIED").ToList();
        runs[0] = runs[0] with
        {
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-SHORT-ENTRY", State = "PASSED" },
                new RunnerStepSource { CaseId = "ACS1-COMMAND-LIST", State = "PASSED" },
                new RunnerStepSource { CaseId = "SECRET-CASE-ID", State = "FAILED" }
            ]
        };

        var check = Aggregate(Source(runs)).Checks[0];
        var detailJson = JsonSerializer.Serialize(StatusCheckDetail.From(check));

        Assert.Equal("产品入口一致性", check.Steps[0].Name);
        Assert.Equal(PublicStatusState.HEALTHY, check.Steps[0].State);
        Assert.Equal("未发现问题。", check.Steps[0].Explanation);
        Assert.Equal("证据校验", check.Steps[1].Name);
        Assert.DoesNotContain("F3-P001-SHORT-ENTRY", detailJson, StringComparison.Ordinal);
        Assert.DoesNotContain("可用命令读取", detailJson, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-CASE-ID", detailJson, StringComparison.Ordinal);
    }

    [Fact]
    public void History_contains_fourteen_beijing_days_and_aggregates_component_states()
    {
        var healthy = Round("mon_66666666666666666666666666666666", "PASSED", "VERIFIED")
            .Select(run => run with
            {
                StartedAtUtc = Now,
                EndedAtUtc = Now.AddSeconds(1)
            });
        var attention = Round("mon_77777777777777777777777777777777", "PASSED", "VERIFIED")
            .Select((run, index) => run with
            {
                StartedAtUtc = Now.AddDays(-1),
                EndedAtUtc = Now.AddDays(-1).AddSeconds(1),
                State = index == 0 ? "FAILED" : "PASSED",
                EvidenceIntegrity = index == 0 ? "FAILED" : "VERIFIED"
            });

        var overview = Aggregate(Source(healthy.Concat(attention)));

        Assert.Equal(14, overview.HistoryDays.Count);
        Assert.Equal("2026-09-06", overview.HistoryDays[12].Date);
        Assert.Equal(PublicStatusState.ATTENTION, overview.HistoryDays[12].State);
        Assert.Equal(1, overview.HistoryDays[12].AttentionRuns);
        Assert.Equal("2026-09-07", overview.HistoryDays[13].Date);
        Assert.Equal(PublicStatusState.HEALTHY, overview.HistoryDays[13].State);
        Assert.Equal(1, overview.HistoryDays[13].HealthyRuns);
        Assert.Equal(14, overview.Checks[0].HistoryDays.Count);
        Assert.Equal(PublicStatusState.ATTENTION, overview.Checks[0].HistoryDays[12].State);
    }

    [Fact]
    public void History_runs_expose_each_monitor_round_time_and_safe_check_states()
    {
        var healthy = Round("mon_66666666666666666666666666666666", "PASSED", "VERIFIED")
            .Select(run => run with { StartedAtUtc = Now, EndedAtUtc = Now.AddSeconds(1) });
        var attention = Round("mon_77777777777777777777777777777777", "PASSED", "VERIFIED")
            .Select((run, index) => run with
            {
                StartedAtUtc = Now.AddDays(-1),
                EndedAtUtc = Now.AddDays(-1).AddSeconds(1),
                State = index == 0 ? "FAILED" : "PASSED",
                EvidenceIntegrity = index == 0 ? "FAILED" : "VERIFIED"
            });

        var history = Aggregate(Source(healthy.Concat(attention))).HistoryRuns;

        Assert.Equal(2, history.Count);
        Assert.Equal(Now.AddSeconds(1), history[0].EndedAtUtc);
        Assert.Equal(PublicStatusState.HEALTHY, history[0].State);
        Assert.Equal(PublicCheckCatalog.All.Count, history[0].Checks.Count);
        Assert.All(history[0].Checks, check => Assert.Equal(PublicStatusState.HEALTHY, check.State));
        Assert.Equal(Now.AddDays(-1).AddSeconds(1), history[1].EndedAtUtc);
        Assert.Equal(PublicStatusState.ATTENTION, history[1].State);
        Assert.Equal(PublicStatusState.ATTENTION, history[1].Checks.Single(check => check.Key == "service-entry").State);
        Assert.Equal(PublicStatusState.HEALTHY, history[1].Checks.Single(check => check.Key == "install-update").State);
    }

    [Fact]
    public void Failed_batch_history_keeps_healthy_components_and_identifies_the_failed_component()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "FAILED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-GPT-5-6-SOL", State = "PASSED" },
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "FAILED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };

        var history = Assert.Single(Aggregate(Source([run])).HistoryRuns,
            item => item.Checks.Any(check => check.Key == "service-entry"));

        Assert.Equal(PublicStatusState.ATTENTION, history.State);
        Assert.Equal(PublicStatusState.HEALTHY, history.Checks.Single(check => check.Key == "service-entry").State);
        Assert.Equal(PublicStatusState.HEALTHY, history.Checks.Single(check => check.Key == "ai-service-connectivity").State);
        Assert.Equal(PublicStatusState.HEALTHY,
            history.Checks.Single(check => check.Key == "ai-service-connectivity").Models![0].State);
        Assert.All(history.Checks.Single(check => check.Key == "ai-service-connectivity").Models!.Skip(1),
            model => Assert.Equal(PublicStatusState.UNKNOWN, model.State));
        Assert.Equal(PublicStatusState.ATTENTION, history.Checks.Single(check => check.Key == "ai-session").State);
    }

    [Fact]
    public void Passed_batch_history_is_not_green_when_its_public_component_projection_requires_attention()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "PASSED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };

        var history = Assert.Single(Aggregate(Source([run])).HistoryRuns,
            item => item.Checks.Any(check => check.Key == "service-entry"));

        Assert.Equal(PublicStatusState.HEALTHY, history.Checks.Single(check => check.Key == "service-entry").State);
        Assert.Equal(PublicStatusState.ATTENTION, history.Checks.Single(check => check.Key == "ai-session").State);
        Assert.Equal(PublicStatusState.ATTENTION, history.State);
    }

    [Fact]
    public void Failed_batch_with_no_attributable_public_failure_exposes_a_batch_result_warning()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "FAILED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" },
                new RunnerStepSource { CaseId = "F3-P003-AGENT-STATE", State = "PASSED" },
                new RunnerStepSource { CaseId = "R1-P006-COMPAT-PAGE", State = "PASSED" },
                new RunnerStepSource { CaseId = "E3-P010-STATUS", State = "PASSED" },
                new RunnerStepSource { CaseId = "CC1-FIRST", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = "PASSED" },
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = "PASSED" },
                new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };

        var history = Assert.Single(Aggregate(Source([run])).HistoryRuns,
            item => item.Checks.Any(check => check.Key == "service-entry"));

        Assert.Equal(PublicStatusState.ATTENTION, history.State);
        Assert.All(history.Checks.Where(check => check.Key != "batch-result"),
            check => Assert.Equal(PublicStatusState.HEALTHY, check.State));
        Assert.Equal(PublicStatusState.ATTENTION,
            Assert.Single(history.Checks, check => check.Key == "batch-result").State);
    }

    [Fact]
    public void Daily_history_counts_each_scheduled_execution_visible_in_timestamped_history()
    {
        RunnerRunSource Scheduled(DateTimeOffset ended, string state, string aiState) => new()
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = state,
            StartedAtUtc = ended.AddMinutes(-1),
            EndedAtUtc = ended,
            EvidenceIntegrity = "VERIFIED",
            Steps =
            [
                new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" },
                new RunnerStepSource { CaseId = "AI-P021-CONNECTIVITY", State = aiState },
                new RunnerStepSource { CaseId = "A2-P016-ORCHESTRATION", State = aiState },
                new RunnerStepSource { CaseId = "R2-P020-SKILL-PACKAGE", State = "PASSED" }
            ],
            Provenance = new RunnerProvenanceSource { RunOrigin = "SCHEDULED", ScheduleId = "automated-suite-v1" }
        };

        var overview = Aggregate(Source([
            Scheduled(Now.AddMinutes(1), "FAILED", "FAILED"),
            Scheduled(Now.AddMinutes(30), "PASSED", "PASSED")
        ]));
        var runs = overview.HistoryRuns.Where(run => run.Checks.Any(check => check.Key == "service-entry")).ToArray();
        var serviceDay = overview.Checks.Single(check => check.Key == "service-entry")
            .HistoryDays.Single(day => day.Date == "2026-09-07");
        var aiDay = overview.Checks.Single(check => check.Key == "ai-service-connectivity")
            .HistoryDays.Single(day => day.Date == "2026-09-07");
        var overallDay = overview.HistoryDays.Single(day => day.Date == "2026-09-07");

        Assert.Equal(2, runs.Length);
        Assert.Equal(2, serviceDay.TotalRuns);
        Assert.Equal(2, serviceDay.HealthyRuns);
        Assert.Equal(2, aiDay.TotalRuns);
        Assert.Equal(1, aiDay.HealthyRuns);
        Assert.Equal(1, aiDay.AttentionRuns);
        Assert.Equal(runs.Length, overallDay.TotalRuns);
        Assert.Equal(1, overallDay.HealthyRuns);
        Assert.Equal(1, overallDay.AttentionRuns);
    }

    [Fact]
    public void Component_day_counts_match_the_checks_actually_listed_in_timestamped_history()
    {
        var manualBatch = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.full-check-suite.v1",
            State = "FAILED",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddMinutes(1),
            EvidenceIntegrity = "VERIFIED",
            Steps = [new RunnerStepSource { CaseId = "F3-P001-LANDING", State = "PASSED" }],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };
        var monitor = Round("mon_99999999999999999999999999999999", "PASSED", "VERIFIED");
        var overview = Aggregate(Source(monitor.Append(manualBatch)));

        foreach (var check in overview.Checks)
        {
            var listed = overview.HistoryRuns
                .SelectMany(run => run.Checks.Where(item => item.Key == check.Key))
                .ToArray();
            var day = check.HistoryDays.Single(item => item.Date == "2026-09-07");
            Assert.Equal(listed.Length, day.TotalRuns);
            Assert.Equal(listed.Count(item => item.State == PublicStatusState.HEALTHY), day.HealthyRuns);
            Assert.Equal(listed.Count(item => item.State == PublicStatusState.ATTENTION), day.AttentionRuns);
        }
    }

    [Fact]
    public void History_overview_uses_projected_component_states_when_monitor_round_has_duplicates()
    {
        var runs = Round("mon_88888888888888888888888888888888", "PASSED", "VERIFIED").ToList();
        runs.Add(runs[0] with
        {
            StartedAtUtc = Now.AddSeconds(2),
            EndedAtUtc = Now.AddSeconds(3)
        });

        var overview = Aggregate(Source(runs));
        var day = overview.HistoryDays.Single(item => item.Date == "2026-09-07");
        var serviceEntryDay = overview.Checks.Single(check => check.Key == "service-entry")
            .HistoryDays.Single(item => item.Date == "2026-09-07");

        Assert.Equal(PublicStatusState.HEALTHY, day.State);
        Assert.Equal(PublicStatusState.HEALTHY, serviceEntryDay.State);
        Assert.Equal(1, day.HealthyRuns);
        Assert.Equal(0, day.AttentionRuns);
    }

    [Fact]
    public void Authentication_history_is_projected_as_hourly_sso_runs()
    {
        var source = Source([]) with
        {
            AuthenticatedBrowserHistory =
            [
                new RunnerAuthenticatedHistoryEntry
                {
                    ObservedAtUtc = DateTimeOffset.Parse("2026-09-07T01:00:00Z"),
                    State = "HEALTHY",
                    Summary = "认证 Session 与固定文字 AI 流程满足脱敏监测合同。"
                },
                new RunnerAuthenticatedHistoryEntry
                {
                    ObservedAtUtc = DateTimeOffset.Parse("2026-09-07T02:00:00Z"),
                    State = "ATTENTION",
                    Summary = "需要维护人员复核。"
                }
            ]
        };

        var history = Aggregate(source).HistoryRuns
            .Where(run => run.Checks.Any(check => check.Key == "sso-authentication"))
            .ToArray();

        Assert.Equal(2, history.Length);
        Assert.Equal("2026-09-07T02:00:00.0000000+00:00", history[0].StartedAtUtc?.ToString("O"));
        Assert.Equal(PublicStatusState.ATTENTION, history[0].Checks.Single().State);
        Assert.Equal(PublicStatusState.HEALTHY, history[1].Checks.Single().State);
    }

    [Fact]
    public void Safe_step_assertions_are_mapped_without_exposing_internal_names()
    {
        var runs = Round("mon_88888888888888888888888888888888", "PASSED", "VERIFIED").ToList();
        runs[0] = runs[0] with
        {
            Steps =
            [
                new RunnerStepSource
                {
                    CaseId = "F3-P001-SHORT-ENTRY",
                    State = "FAILED",
                    Assertions =
                    [
                        new RunnerAssertionSource { Name = "http_200", Passed = false },
                        new RunnerAssertionSource { Name = "secret_token_match", Passed = true }
                    ]
                }
            ]
        };

        var step = Aggregate(Source(runs)).Checks[0].Steps[0];

        Assert.Single(step.Assertions);
        Assert.Equal("HTTP 成功响应", step.Assertions[0].Label);
        Assert.Equal(PublicStatusState.ATTENTION, step.Assertions[0].State);
    }

    [Fact]
    public void Source_unavailable_replaces_component_history_with_unknown_days()
    {
        var previous = Aggregate(Source(Round("mon_99999999999999999999999999999999", "PASSED", "VERIFIED")));

        var unavailable = new StatusSnapshotAggregator(new FixedTimeProvider(Now))
            .SourceUnavailable(previous, Now.AddMinutes(1));

        Assert.All(unavailable.HistoryDays, day => Assert.Equal(PublicStatusState.UNKNOWN, day.State));
        Assert.All(unavailable.Checks.SelectMany(check => check.HistoryDays), day => Assert.Equal(PublicStatusState.UNKNOWN, day.State));
    }

    [Theory]
    [InlineData("FAILED", PublicStatusState.ATTENTION, "本项需要维护人员在后台查看详情。")]
    [InlineData("BLOCKED", PublicStatusState.ATTENTION, "当前条件不足，本项尚未完成。")]
    [InlineData("RUNNING", PublicStatusState.CHECKING, "正在检查。")]
    [InlineData("unexpected", PublicStatusState.UNKNOWN, "结果状态暂未确认。")]
    public void Step_reasons_are_derived_only_from_safe_state(
        string stepState,
        PublicStatusState expectedState,
        string expectedReason)
    {
        var runs = Round("mon_55555555555555555555555555555555", "PASSED", "VERIFIED").ToList();
        runs[2] = runs[2] with
        {
            Steps = [new RunnerStepSource { CaseId = "ACS1-COMMAND-LIST", State = stepState }]
        };

        var step = Aggregate(Source(runs)).Checks[2].Steps[0];

        Assert.Equal("可用命令读取", step.Name);
        Assert.Equal(expectedState, step.State);
        Assert.Equal(expectedReason, step.Explanation);
    }

    [Fact]
    public void Ai_runner_exception_exposes_a_safe_failure_stage_when_no_steps_were_written()
    {
        var run = new RunnerRunSource
        {
            ScenarioId = "service.blackbox.ai-command-orchestration.v1",
            State = "ERROR",
            StartedAtUtc = Now,
            EndedAtUtc = Now.AddSeconds(1),
            TargetAccessed = false,
            EvidenceIntegrity = "VERIFIED",
            ErrorCode = "BLACKBOX_RUNNER_EXCEPTION",
            ErrorMessage = "UnauthorizedAccessException",
            Message = "黑盒执行器自身发生异常。",
            Steps = [],
            Provenance = new RunnerProvenanceSource { RunOrigin = "MANUAL" }
        };

        var detail = Aggregate(Source([run])).Checks.Single(check => check.Key == "ai-session");

        Assert.Equal(PublicStatusState.ATTENTION, detail.State);
        var failure = Assert.Single(detail.Steps, step => step.Name == "AI 编排启动");
        Assert.Equal(PublicStatusState.ATTENTION, failure.State);
        Assert.Contains("未访问目标服务", failure.Explanation, StringComparison.Ordinal);
        Assert.DoesNotContain("UnauthorizedAccessException", failure.Explanation, StringComparison.Ordinal);
    }

    private static StatusOverview Aggregate(RunnerSourceSnapshot source) =>
        new StatusSnapshotAggregator(new FixedTimeProvider(Now)).Aggregate(source);

    private static RunnerSourceSnapshot Source(IEnumerable<RunnerRunSource> runs) => new(
        ReadyStatus(),
        ReadyMetrics(),
        runs.ToArray(),
        0,
        [UsableSchedule()],
        null);

    private static RunnerMetricsSource ReadyMetrics() => new()
    {
        Ready = true,
        ServiceState = "READY",
        EvidenceWarningCount = 0,
        ScheduleSuspended = false
    };

    private static RunnerStatusSource ReadyStatus() => new()
    {
        Service = "online",
        State = "READY",
        TargetAccessEnabled = true,
        TargetServiceConfigured = true,
        ReadOnlyAccessEnabled = true,
        ReleaseMetadataConfigured = true,
        AllowExecutorObservation = true,
        AllowCommandTests = true,
        AiCommandOrchestrationEnabled = true,
        SkillPackageEnabled = true
    };

    private static RunnerScheduleSource UsableSchedule() => new()
    {
        ScheduleId = "automated-suite-v1",
        Enabled = true,
        State = "READY",
        Cadence = "DAILY",
        TimeZone = "Asia/Shanghai",
        TimeLocal = "10:00",
        WindowStartLocal = "09:00",
        WindowEndLocal = "18:00"
    };

    private static IReadOnlyList<RunnerRunSource> Round(string requestId, string state, string integrity)
    {
        var started = DateTimeOffset.Parse("2026-09-07T00:00:00Z");
        return PublicCheckCatalog.All.Select((definition, index) => new RunnerRunSource
        {
            ScenarioId = definition.ScenarioId,
            State = state,
            StartedAtUtc = started.AddMinutes(index),
            EndedAtUtc = started.AddMinutes(index + 1),
            DurationMs = 60_000,
            EvidenceIntegrity = integrity,
            Provenance = new RunnerProvenanceSource
            {
                RunOrigin = "MONITOR",
                MonitorProfileId = "monitor-suite-v1",
                MonitorRequestId = requestId
            }
        }).ToArray();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
