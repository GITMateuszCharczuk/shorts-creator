using System.Net;
using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Application.Reporting;
using DiagnosisRegistry.Api.Domain;
using DiagnosisRegistry.Api.Infrastructure;

namespace DiagnosisRegistry.Tests;

public class ClinicalStatusTransitionTests
{
    [Fact]
    public void Resolved_to_active_is_forbidden()
    {
        Assert.False(DiagnosisRules.IsTransitionAllowed(ClinicalStatus.Resolved, ClinicalStatus.Active));
    }

    [Theory]
    [InlineData(ClinicalStatus.Active, ClinicalStatus.Resolved)]
    [InlineData(ClinicalStatus.Active, ClinicalStatus.Recurrence)]
    [InlineData(ClinicalStatus.Resolved, ClinicalStatus.Recurrence)]
    [InlineData(ClinicalStatus.Recurrence, ClinicalStatus.Active)]
    [InlineData(ClinicalStatus.Recurrence, ClinicalStatus.Resolved)]
    public void Other_transitions_are_allowed(ClinicalStatus from, ClinicalStatus to)
    {
        Assert.True(DiagnosisRules.IsTransitionAllowed(from, to));
    }
}

public class ReportingClassificationTests
{
    [Fact]
    public void Accepted_202_is_success()
    {
        var outcome = ReportingRegistryHttpClient.Classify(HttpStatusCode.Accepted);
        Assert.Equal(SubmissionOutcomeKind.Accepted, outcome.Kind);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public void Content_rejections_are_permanent_and_must_not_be_retried(HttpStatusCode status)
    {
        var outcome = ReportingRegistryHttpClient.Classify(status);
        Assert.Equal(SubmissionOutcomeKind.PermanentFailure, outcome.Kind);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public void Server_failures_are_transient_and_may_be_retried(HttpStatusCode status)
    {
        var outcome = ReportingRegistryHttpClient.Classify(status);
        Assert.Equal(SubmissionOutcomeKind.TransientFailure, outcome.Kind);
    }
}

public class PagingTests
{
    private static readonly RegistryOptions Options = new()
    {
        MaxPageSize = 50,
        DefaultPageSize = 20,
    };

    [Fact]
    public void Page_size_above_hard_limit_is_clamped_down()
    {
        var (_, pageSize) = Paging.Clamp(1, 5000, Options);
        Assert.Equal(50, pageSize);
    }

    [Fact]
    public void Defaults_apply_when_client_sends_nothing()
    {
        var (page, pageSize) = Paging.Clamp(null, null, Options);
        Assert.Equal(1, page);
        Assert.Equal(20, pageSize);
    }

    [Fact]
    public void Nonsense_values_are_normalized()
    {
        var (page, pageSize) = Paging.Clamp(-3, 0, Options);
        Assert.Equal(1, page);
        Assert.Equal(1, pageSize);
    }
}
