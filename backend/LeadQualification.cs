public sealed record LeadQualificationInput(
    string LeadId,
    string BusinessName,
    string Segment,
    bool IsActive,
    int YearsInOperation,
    bool HasVisibleCommercialStructure,
    bool OffersHighValueOrRecurringServices,
    bool HasPreviousBrandOrDigitalInvestment,
    bool HasOrganizedCommercialChannels,
    bool HasRecentPublicActivity,
    bool HasOwnWebsite,
    bool WebsiteWorksWellOnMobile,
    bool WebsiteIsSlowOrHardToNavigate,
    bool HasBrokenLinks,
    bool HasVisibleContactOrQuote,
    bool HasFragmentedOrInconsistentInformation,
    bool HasUsefulContentWithAuthorizationPotential,
    bool HasPublicCommercialContact,
    bool ProblemHasDemonstrableEvidence,
    bool DecisionLikelyConcentrated,
    bool ScopeFitsControlledPackage,
    bool HumanReviewedQualification,
    bool HumanConfirmedCommercialChannel,
    string? ReportedCapitalSocial = null);

public sealed record QualificationCriterionScore(
    string Criterion,
    int Points,
    int MaxPoints,
    string Source,
    string Justification);

public sealed record QualificationDimension(
    string Id,
    string Name,
    int Score,
    int MaxScore,
    IReadOnlyList<QualificationCriterionScore> Criteria);

public sealed record QualificationEvidence(
    string Label,
    string Source,
    string Details);

public sealed record QualificationDecision(
    string Priority,
    string Action,
    bool RequiresHumanReview,
    bool CanEnterPreviewQueue,
    IReadOnlyList<string> Reasons);

public sealed record QualificationReview(
    string Decision,
    string Reason,
    string Actor,
    DateTime ReviewedAt);

public sealed record PreviewSummary(
    Guid Id,
    string Url,
    string TemplateKey,
    string Status,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    Guid? EnrichmentRunId = null);

public sealed record LeadQualificationResult(
    string LeadId,
    string BusinessName,
    string Segment,
    DateOnly EvaluatedAt,
    QualificationDimension InvestmentCapacity,
    QualificationDimension DigitalNeed,
    QualificationDimension SalesEase,
    int FinalScore,
    QualificationDecision Decision,
    IReadOnlyList<QualificationEvidence> AutomaticSignals,
    IReadOnlyList<QualificationEvidence> ManualConfirmations,
    IReadOnlyList<QualificationEvidence> IgnoredSignals,
    QualificationReview? Review = null,
    PreviewSummary? Preview = null,
    string? City = null,
    string? State = null,
    string? SourceName = null,
    string? BusinessStatus = null);

public static class LeadQualificationEngine
{
    private const string Automatic = "automatic_signal";
    private const string Manual = "manual_confirmation";
    private const string Ignored = "ignored_signal";

    public static LeadQualificationResult Evaluate(LeadQualificationInput input)
    {
        var investmentCapacity = ScoreInvestmentCapacity(input);
        var digitalNeed = ScoreDigitalNeed(input);
        var salesEase = ScoreSalesEase(input);
        var finalScore = investmentCapacity.Score + digitalNeed.Score + salesEase.Score;

        return new LeadQualificationResult(
            input.LeadId,
            input.BusinessName,
            input.Segment,
            DateOnly.FromDateTime(DateTime.UtcNow),
            investmentCapacity,
            digitalNeed,
            salesEase,
            finalScore,
            Decide(input, investmentCapacity.Score, digitalNeed.Score, finalScore),
            BuildAutomaticSignals(input),
            BuildManualConfirmations(input),
            BuildIgnoredSignals(input));
    }

    private static QualificationDimension ScoreInvestmentCapacity(LeadQualificationInput input)
    {
        var criteria = new List<QualificationCriterionScore>
        {
            new(
                "Empresa ativa e tempo de operação",
                input.IsActive ? (input.YearsInOperation >= 3 ? 10 : 8) : 0,
                10,
                Automatic,
                input.IsActive
                    ? $"Cadastro ativo com {input.YearsInOperation} ano(s) de operação observado(s)."
                    : "Cadastro sem atividade atual observável; não soma capacidade."),
            new(
                "Estrutura comercial visível",
                input.HasVisibleCommercialStructure ? 8 : 0,
                8,
                Automatic,
                input.HasVisibleCommercialStructure
                    ? "Há estrutura empresarial pública observável, como ponto, equipe, veículos, unidades ou operação organizada."
                    : "Não há estrutura comercial suficiente em fonte empresarial pública."),
            new(
                "Serviços de maior valor ou recorrência",
                input.OffersHighValueOrRecurringServices ? 8 : 0,
                8,
                Automatic,
                input.OffersHighValueOrRecurringServices
                    ? "O segmento oferece serviços recorrentes ou de maior tíquete, sem estimar faturamento."
                    : "Não há sinal claro de serviço recorrente ou de maior valor."),
            new(
                "Investimento prévio em marca ou digital",
                input.HasPreviousBrandOrDigitalInvestment ? 8 : 0,
                8,
                Automatic,
                input.HasPreviousBrandOrDigitalInvestment
                    ? "Há indícios públicos de investimento anterior em marca, site, fotos, anúncios ou presença digital."
                    : "Não foram encontrados indícios de investimento prévio em marca ou presença digital."),
            new(
                "Canais comerciais organizados e atividade recente",
                (input.HasOrganizedCommercialChannels ? 3 : 0) + (input.HasRecentPublicActivity ? 3 : 0),
                6,
                Automatic,
                BuildChannelsJustification(input))
        };

        return new QualificationDimension(
            "investment_capacity",
            "Capacidade provável de investimento",
            criteria.Sum(criterion => criterion.Points),
            40,
            criteria);
    }

    private static QualificationDimension ScoreDigitalNeed(LeadQualificationInput input)
    {
        var criteria = new List<QualificationCriterionScore>
        {
            new(
                "Ausência de site próprio",
                input.HasOwnWebsite ? 0 : 12,
                12,
                Automatic,
                input.HasOwnWebsite
                    ? "Site próprio encontrado; a necessidade deve vir de qualidade e conversão."
                    : "Nenhum site próprio foi identificado nas fontes permitidas."),
            new(
                "Site ruim no celular",
                input.HasOwnWebsite && !input.WebsiteWorksWellOnMobile ? 8 : 0,
                8,
                Automatic,
                !input.HasOwnWebsite
                    ? "Sem site próprio para avaliação mobile."
                    : input.WebsiteWorksWellOnMobile
                        ? "Site observado funciona bem no celular."
                        : "Site observado apresenta problema relevante no celular."),
            new(
                "Lentidão, navegação difícil ou links quebrados",
                input.HasOwnWebsite
                    ? (input.WebsiteIsSlowOrHardToNavigate ? 4 : 0) + (input.HasBrokenLinks ? 4 : 0)
                    : 0,
                8,
                Automatic,
                BuildTechnicalNeedJustification(input)),
            new(
                "Contato e orçamento pouco visíveis",
                input.HasVisibleContactOrQuote ? 0 : 6,
                6,
                Automatic,
                input.HasVisibleContactOrQuote
                    ? "Contato comercial e pedido de orçamento aparecem com boa visibilidade."
                    : "Contato comercial ou pedido de orçamento não ficam visíveis o bastante."),
            new(
                "Informações fragmentadas ou inconsistentes",
                input.HasFragmentedOrInconsistentInformation ? 4 : 0,
                4,
                Automatic,
                input.HasFragmentedOrInconsistentInformation
                    ? "Informações úteis aparecem espalhadas, incompletas ou inconsistentes entre canais."
                    : "As informações públicas observadas estão coerentes entre canais."),
            new(
                "Conteúdo útil reorganizável após autorização",
                input.HasUsefulContentWithAuthorizationPotential ? 2 : 0,
                2,
                Automatic,
                input.HasUsefulContentWithAuthorizationPotential
                    ? "Existe conteúdo empresarial útil que pode ser reorganizado somente após autorização."
                    : "Não há conteúdo empresarial suficiente para reaproveitamento autorizado.")
        };

        return new QualificationDimension(
            "digital_need",
            "Necessidade digital",
            criteria.Sum(criterion => criterion.Points),
            40,
            criteria);
    }

    private static QualificationDimension ScoreSalesEase(LeadQualificationInput input)
    {
        var criteria = new List<QualificationCriterionScore>
        {
            new(
                "Responsável comercial acessível por canal público",
                input.HasPublicCommercialContact ? 5 : 0,
                5,
                Automatic,
                input.HasPublicCommercialContact
                    ? "Existe canal comercial público da empresa para abordagem controlada."
                    : "Não há canal comercial público suficiente para abordagem."),
            new(
                "Problema fácil de demonstrar com evidências",
                input.ProblemHasDemonstrableEvidence ? 5 : 0,
                5,
                Automatic,
                input.ProblemHasDemonstrableEvidence
                    ? "O problema digital pode ser demonstrado com evidências objetivas."
                    : "O problema ainda não é demonstrável de forma simples."),
            new(
                "Decisão concentrada no proprietário ou gestor",
                input.DecisionLikelyConcentrated ? 5 : 0,
                5,
                Manual,
                input.DecisionLikelyConcentrated
                    ? "Revisão humana indica decisão provavelmente concentrada em proprietário ou gestor."
                    : "A cadeia de decisão não foi confirmada como simples."),
            new(
                "Escopo compatível com oferta controlada",
                input.ScopeFitsControlledPackage ? 5 : 0,
                5,
                Manual,
                input.ScopeFitsControlledPackage
                    ? "Escopo compatível com Vitrine Essencial ou Vitrine Renovada."
                    : "Escopo ainda não cabe com segurança em uma oferta controlada.")
        };

        return new QualificationDimension(
            "sales_ease",
            "Facilidade de venda",
            criteria.Sum(criterion => criterion.Points),
            20,
            criteria);
    }

    private static QualificationDecision Decide(
        LeadQualificationInput input,
        int investmentCapacityScore,
        int digitalNeedScore,
        int finalScore)
    {
        var reasons = new List<string>();

        if (investmentCapacityScore < 22)
        {
            reasons.Add("Capacidade provável de investimento abaixo de 22/40 bloqueia geração de preview.");
        }

        if (digitalNeedScore < 22)
        {
            reasons.Add("Necessidade digital abaixo de 22/40 bloqueia abordagem comercial.");
        }

        if (reasons.Count > 0)
        {
            return new QualificationDecision(
                finalScore >= 60 ? "blocked" : "archive",
                investmentCapacityScore < 22 ? "do_not_generate_preview" : "do_not_approach",
                true,
                false,
                reasons);
        }

        if (finalScore >= 75)
        {
            var hasRequiredManualReview = input.HumanReviewedQualification && input.HumanConfirmedCommercialChannel;
            reasons.Add(hasRequiredManualReview
                ? "Score entre 75 e 100 com revisão humana e canal comercial confirmados."
                : "Score entre 75 e 100; falta revisão humana antes da fila de preview.");

            return new QualificationDecision(
                "high",
                hasRequiredManualReview ? "enter_preview_queue" : "human_review_before_preview",
                !hasRequiredManualReview,
                hasRequiredManualReview,
                reasons);
        }

        if (finalScore >= 60)
        {
            return new QualificationDecision(
                "manual_review",
                "manual_review_before_investment",
                true,
                false,
                new[] { "Score entre 60 e 74 exige revisão manual antes de investir tempo." });
        }

        return new QualificationDecision(
            "archive",
            "archive",
            false,
            false,
            new[] { "Score abaixo de 60 deve ser arquivado." });
    }

    private static IReadOnlyList<QualificationEvidence> BuildAutomaticSignals(LeadQualificationInput input)
    {
        return new[]
        {
            new QualificationEvidence(
                "Situação empresarial",
                Automatic,
                input.IsActive ? "Empresa ativa em sinal empresarial público." : "Empresa sem atividade atual observável."),
            new QualificationEvidence(
                "Presença digital",
                Automatic,
                input.HasOwnWebsite ? "Site próprio localizado para diagnóstico." : "Site próprio não localizado."),
            new QualificationEvidence(
                "Canal comercial",
                Automatic,
                input.HasPublicCommercialContact ? "Canal comercial público identificado." : "Canal comercial público não confirmado automaticamente.")
        };
    }

    private static IReadOnlyList<QualificationEvidence> BuildManualConfirmations(LeadQualificationInput input)
    {
        return new[]
        {
            new QualificationEvidence(
                "Revisão humana da pontuação",
                Manual,
                input.HumanReviewedQualification ? "Pontuação revisada antes de investir em preview." : "Pontuação ainda aguardando revisão humana."),
            new QualificationEvidence(
                "Canal comercial público",
                Manual,
                input.HumanConfirmedCommercialChannel ? "Canal comercial validado manualmente como público da empresa." : "Canal comercial ainda sem confirmação manual.")
        };
    }

    private static IReadOnlyList<QualificationEvidence> BuildIgnoredSignals(LeadQualificationInput input)
    {
        if (string.IsNullOrWhiteSpace(input.ReportedCapitalSocial))
        {
            return Array.Empty<QualificationEvidence>();
        }

        return new[]
        {
            new QualificationEvidence(
                "Capital social",
                Ignored,
                "Capital social informado foi ignorado no cálculo e não é tratado como faturamento atual.")
        };
    }

    private static string BuildChannelsJustification(LeadQualificationInput input)
    {
        return (input.HasOrganizedCommercialChannels, input.HasRecentPublicActivity) switch
        {
            (true, true) => "Canais comerciais organizados e atividade pública recente foram observados.",
            (true, false) => "Canais comerciais organizados foram observados, mas sem atividade recente suficiente.",
            (false, true) => "Há atividade pública recente, mas os canais comerciais ainda parecem desorganizados.",
            _ => "Não há sinais suficientes de canais comerciais organizados ou atividade recente."
        };
    }

    private static string BuildTechnicalNeedJustification(LeadQualificationInput input)
    {
        return (input.WebsiteIsSlowOrHardToNavigate, input.HasBrokenLinks) switch
        {
            (true, true) => "Site apresenta lentidão, navegação difícil e links quebrados.",
            (true, false) => "Site apresenta lentidão ou navegação difícil.",
            (false, true) => "Site apresenta links quebrados.",
            _ => "Não foram observados problemas técnicos relevantes nesse critério."
        };
    }
}

public static class LeadQualificationSamples
{
    public static IReadOnlyList<LeadQualificationResult> GetQualifiedLeads()
    {
        return GetInputs().Select(LeadQualificationEngine.Evaluate).ToArray();
    }

    private static IReadOnlyList<LeadQualificationInput> GetInputs()
    {
        return new[]
        {
            new LeadQualificationInput(
                "lead-piloto-001",
                "Empresa piloto de climatização",
                "Climatização e refrigeração",
                IsActive: true,
                YearsInOperation: 6,
                HasVisibleCommercialStructure: true,
                OffersHighValueOrRecurringServices: true,
                HasPreviousBrandOrDigitalInvestment: true,
                HasOrganizedCommercialChannels: true,
                HasRecentPublicActivity: true,
                HasOwnWebsite: true,
                WebsiteWorksWellOnMobile: false,
                WebsiteIsSlowOrHardToNavigate: true,
                HasBrokenLinks: false,
                HasVisibleContactOrQuote: false,
                HasFragmentedOrInconsistentInformation: true,
                HasUsefulContentWithAuthorizationPotential: true,
                HasPublicCommercialContact: true,
                ProblemHasDemonstrableEvidence: true,
                DecisionLikelyConcentrated: true,
                ScopeFitsControlledPackage: true,
                HumanReviewedQualification: true,
                HumanConfirmedCommercialChannel: true,
                ReportedCapitalSocial: "informado em cadastro público"),
            new LeadQualificationInput(
                "lead-piloto-002",
                "Empresa piloto autoelétrica",
                "Oficinas mecânicas e autoelétricas",
                IsActive: true,
                YearsInOperation: 4,
                HasVisibleCommercialStructure: true,
                OffersHighValueOrRecurringServices: true,
                HasPreviousBrandOrDigitalInvestment: false,
                HasOrganizedCommercialChannels: true,
                HasRecentPublicActivity: true,
                HasOwnWebsite: false,
                WebsiteWorksWellOnMobile: false,
                WebsiteIsSlowOrHardToNavigate: false,
                HasBrokenLinks: false,
                HasVisibleContactOrQuote: false,
                HasFragmentedOrInconsistentInformation: true,
                HasUsefulContentWithAuthorizationPotential: true,
                HasPublicCommercialContact: true,
                ProblemHasDemonstrableEvidence: true,
                DecisionLikelyConcentrated: false,
                ScopeFitsControlledPackage: true,
                HumanReviewedQualification: false,
                HumanConfirmedCommercialChannel: false),
            new LeadQualificationInput(
                "lead-piloto-003",
                "Empresa piloto de manutenção elétrica",
                "Eletricistas e manutenção elétrica",
                IsActive: true,
                YearsInOperation: 1,
                HasVisibleCommercialStructure: false,
                OffersHighValueOrRecurringServices: true,
                HasPreviousBrandOrDigitalInvestment: false,
                HasOrganizedCommercialChannels: false,
                HasRecentPublicActivity: true,
                HasOwnWebsite: false,
                WebsiteWorksWellOnMobile: false,
                WebsiteIsSlowOrHardToNavigate: false,
                HasBrokenLinks: false,
                HasVisibleContactOrQuote: false,
                HasFragmentedOrInconsistentInformation: true,
                HasUsefulContentWithAuthorizationPotential: true,
                HasPublicCommercialContact: true,
                ProblemHasDemonstrableEvidence: true,
                DecisionLikelyConcentrated: true,
                ScopeFitsControlledPackage: true,
                HumanReviewedQualification: true,
                HumanConfirmedCommercialChannel: true),
            new LeadQualificationInput(
                "lead-piloto-004",
                "Empresa piloto com site adequado",
                "Marcenarias e móveis planejados",
                IsActive: true,
                YearsInOperation: 5,
                HasVisibleCommercialStructure: true,
                OffersHighValueOrRecurringServices: true,
                HasPreviousBrandOrDigitalInvestment: true,
                HasOrganizedCommercialChannels: true,
                HasRecentPublicActivity: true,
                HasOwnWebsite: true,
                WebsiteWorksWellOnMobile: true,
                WebsiteIsSlowOrHardToNavigate: false,
                HasBrokenLinks: false,
                HasVisibleContactOrQuote: true,
                HasFragmentedOrInconsistentInformation: false,
                HasUsefulContentWithAuthorizationPotential: false,
                HasPublicCommercialContact: true,
                ProblemHasDemonstrableEvidence: false,
                DecisionLikelyConcentrated: true,
                ScopeFitsControlledPackage: false,
                HumanReviewedQualification: false,
                HumanConfirmedCommercialChannel: false)
        };
    }
}
