using Epic.Backlog;
using Epic.Backlog.Domain;
using Epic.Designer.Contracts;
using Epic.Index;
using Epic.Reviews.Contracts;
using Epic.Reviews.Live;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Reviews.Live;

/// <summary>Keep references distinct across Backlogs, Index revisions and local Designer domains.</summary>
internal sealed class ReviewSources(IServiceProvider services)
{
    /// <summary>Re-resolve the exact selection during queueing so a stale preview cannot change the brief.</summary>
    internal async Task<ContextPin[]> ResolveAsync(string source, Guid local, Guid connected, CancellationToken token, string[]? selected = null)
    {
        List<ContextPin> pins = [];
        bool Included(string key) => selected == null || selected.Contains(key, StringComparer.Ordinal);
        bool Within(string prefix) => selected == null || selected.Any(key => key.StartsWith(prefix, StringComparison.Ordinal));
        switch (source)
        {
            case "Designer":
                IDesignerDefinitions definitions = services.GetRequiredService<IDesignerDefinitions>();
                IDesignerProcesses processes = services.GetRequiredService<IDesignerProcesses>();
                foreach (DomainDetail domain in await definitions.ListDomainsAsync(local, token).ConfigureAwait(false))
                {
                    if (!Within(domain.Id + "/"))
                    {
                        continue;
                    }

                    foreach (ScenarioDetail scenario in (await processes.ListScenariosAsync(local, domain.Id, token).ConfigureAwait(false)).Where(x => Included($"{domain.Id}/{x.Id}")))
                    {
                        ScenarioNarrative n = scenario.Narrative;
                        pins.Add(new(source, $"{domain.Id}/{scenario.Id}", $"{scenario.Version}", scenario.Title,
                            string.Join("\n", new[] { n.BusinessPurpose, $"Role: {n.Interaction.Participant}", $"Trigger: {n.Interaction.Trigger}" }
                                .Concat(n.StartingFacts.Preconditions).Concat(n.StartingFacts.Assumptions).Concat(n.Interaction.InformationUsed)
                                .Concat(n.Interaction.Actions).Concat(n.SuccessfulOutcome.Select(x => "Expected: " + x))
                                .Concat(n.AlternativeOutcomes.Select(x => $"{x.Title}: {x.Outcome} {x.Unresolved}"))
                                .Concat(n.OpenQuestions.Select(x => $"Unresolved: {x.Question} blocks {x.Blocks}")))));
                    }
                }
                break;
            case "Backlog":
                IBacklogOperations backlog = services.GetRequiredKeyedService<IBacklogOperations>(BacklogStorage.Connected);
                BacklogView current = await backlog.ReadAsync(connected, token);
                foreach (RequirementDetail requirement in current.Requirements)
                {
                    pins.Add(new(source, "requirement/" + requirement.Id, requirement.DescriptionVersion, "Requirement " + requirement.Id, requirement.Description));
                }

                foreach (BacklogChoice plan in current.Backlogs.Where(x => Within(x.Id.ToString("D") + "/")))
                {
                    BacklogView view = current.BacklogId == plan.Id ? current : await backlog.ReadAsync(connected, token, plan.Id);
                    string prefix = plan.Id.ToString("D") + "/";
                    foreach (Milestone m in view.Plan.Milestones)
                    {
                        pins.Add(new(source, prefix + "milestone/" + m.Id, view.Version, plan.Name + " / Milestone · " + m.Title, m.Outcome ?? m.Title));
                    }

                    foreach (Gate g in view.Plan.Gates)
                    {
                        pins.Add(new(source, prefix + "gate/" + g.Id, view.Version, plan.Name + " / Gate · " + g.Title, g.Criterion));
                    }

                    foreach (AcceptanceTest test in view.Plan.Tests)
                    {
                        pins.Add(new(source, prefix + "criterion/" + test.Id, view.Version, plan.Name + " / Acceptance · " + test.Title, test.Criterion));
                    }
                }
                break;
            case "Index":
                IndexOperations indexes = services.GetRequiredKeyedService<IndexOperations>(IndexStorage.Connected);
                foreach (IndexEntry index in (await indexes.Catalogs.CatalogAsync(token)).Indexes.Where(x => x.WorkspaceId == connected && Within(x.ShortKey + "/")))
                {
                    foreach (DossierEntry entry in await indexes.Dossiers.ListDossiersAsync(connected, index.ShortKey, token))
                    {
                        string prefix = $"{index.ShortKey}/{entry.Id}/";
                        if (!Within(prefix))
                        {
                            continue;
                        }

                        DossierRead dossier = await indexes.Dossiers.ReadDossierAsync(connected, index.ShortKey, entry.Id, entry.RevisionId, token);
                        void Add(DossierPageRead page) => pins.Add(new(source, $"{index.ShortKey}/{entry.Id}/{page.Id}",
                            $"{entry.RevisionId}/{page.RevisionId}", $"{index.Title} / {page.Title}", page.Markdown));
                        if (Included(prefix + dossier.MainPage.Id))
                        {
                            Add(dossier.MainPage);
                        }
                        foreach (DossierLink link in dossier.Subpages.Where(x => x.HasContent))
                        {
                            if (selected == null)
                            {
                                pins.Add(new(source, prefix + link.PageId, $"{entry.RevisionId}/{link.RevisionId}", $"{index.Title} / {link.Title}", ""));
                            }
                            else if (Included(prefix + link.PageId))
                            {
                                Add(await indexes.Dossiers.ReadDossierPageAsync(connected, index.ShortKey, entry.Id, entry.RevisionId, link.PageId, token));
                            }
                        }
                    }
                }
                break;
            default:
                throw new ReviewValidationException("Choose Designer, Index or Backlog.");
        }

        return selected == null ? [.. pins.Select(x => x with { Text = "" })] : [.. pins.Where(x => Included(x.Key))];
    }
}
