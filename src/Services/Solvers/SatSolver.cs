// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using NanoByte.SatSolver;
using ZeroInstall.Model.Selection;
using ZeroInstall.Services.Native;

namespace ZeroInstall.Services.Solvers;

/// <summary>
/// Uses a boolean satisfiability solver to solve <see cref="Requirements"/>.
/// </summary>
/// <param name="candidateProvider">Generates <see cref="SelectionCandidate"/>s for the solver to choose from.</param>
public class SatSolver(ISelectionCandidateProvider candidateProvider) : ISolver
{
    /// <inheritdoc/>
    public Selections Solve(Requirements requirements)
    {
        requirements = requirements.ForCurrentSystem();
        Log.Info($"Running SAT Solver for {requirements}");
        return new SolverRun(requirements, candidateProvider).Solve();
    }

    /// <summary>Discriminated key for SAT variables: an implementation candidate, a command of an implementation candidate or a CPU group sentinel.</summary>
    private closed record NodeKey;
    private sealed record ImplNode(SelectionCandidate Candidate) : NodeKey;
    private sealed record CommandNode(SelectionCandidate Candidate, string CommandName) : NodeKey;
    private sealed record CpuGroupNode(CpuGroup Group) : NodeKey;

    /// <summary>Identifies a role: an interface and whether a source implementation or a binary of it is needed.</summary>
    private sealed record RoleKey(FeedUri InterfaceUri, bool Source);

    private sealed class RoleData
    {
        public required Requirements BaselineRequirements { get; init; }
        public required IReadOnlyList<SelectionCandidate> Candidates { get; init; }
        public AtMostOneConstraint<NodeKey>? AtMostOne { get; set; }
    }

    private class SolverRun(Requirements requirements, ISelectionCandidateProvider candidateProvider) : SolverRunBase(requirements, candidateProvider)
    {
        private readonly Requirements _rootRequirements = requirements.ForCurrentSystem();
        private readonly SatProblem<NodeKey> _problem = new();
        private readonly Dictionary<RoleKey, RoleData> _roles = [];
        private readonly HashSet<CpuGroup> _cpuGroups = [];
        private readonly Queue<RoleKey> _encodingQueue = new();
        private readonly Queue<(SelectionCandidate Candidate, string CommandName)> _commandQueue = new();
        private readonly HashSet<(SelectionCandidate, string)> _encodedCommands = [];
        private readonly Dictionary<SelectionCandidate, RoleData> _candidateRole = [];

        protected override bool TryFulfill(SolverDemand rootDemand)
        {
            Selections = new() {InterfaceUri = rootDemand.Requirements.InterfaceUri, Command = rootDemand.Requirements.Command};

            BuildProblem(rootDemand);
            if (_problem.Solve(Decide) is {} model)
            {
                ExtractSelections(model, rootDemand.Requirements);
                return true;
            }

            return false;
        }

    /// <inheritdoc/>
        protected override string GetFailureDetails()
            => SolverDiagnostics.Build(
                _rootRequirements,
                _roles.GroupBy(x => x.Key.InterfaceUri, x => x.Value.Candidates)
                      .ToDictionary(x => x.Key, x => (IReadOnlyList<SelectionCandidate>)[..x.SelectMany(candidates => candidates)]),
                CandidateProvider.FailedFeeds);

        private void BuildProblem(SolverDemand rootDemand)
        {
            var rootRole = VisitRole(rootDemand.Requirements);

            // Root: at least one candidate matching the requested command (and version, distribution, etc.) must be selected.
            var rootMatching = rootRole.Candidates.Where(c => MatchesRequirements(c, rootDemand.Requirements)).ToList();
            if (rootMatching.Count == 0)
            {
                _problem.AddClause(); // empty clause -> unsat
                return;
            }
            _problem.AddClause(rootMatching.Select(LitFor));

            // The requested command must be active on the selected root candidate.
            if (!string.IsNullOrEmpty(rootDemand.Requirements.Command))
                _problem.AddClause(rootMatching.Select(x => CommandLitFor(x, rootDemand.Requirements.Command)));

            // Drain both queues. Either may add work to the other (encoding deps visits new roles; encoding runners/bindings queues new commands).
            while (_encodingQueue.Count > 0 || _commandQueue.Count > 0)
            {
                while (_encodingQueue.Count > 0)
                {
                    var role = _roles[_encodingQueue.Dequeue()];
                    foreach (var candidate in role.Candidates)
                        EncodeCandidateImplLevel(candidate, role.BaselineRequirements);
                }
                while (_commandQueue.Count > 0)
                {
                    var (candidate, commandName) = _commandQueue.Dequeue();
                    EncodeCandidateCommand(candidate, commandName);
                }
            }

            // Cross-role CPU group constraint: e.g. AtMostOne(32, 64).
            if (_cpuGroups.Count >= 2)
                _problem.AtMostOne(_cpuGroups.Select(g => Literal.Of<NodeKey>(new CpuGroupNode(g))));

            // Selections can only hold a single implementation per interface, so source and binary implementations of the same interface are mutually exclusive.
            foreach (var roles in _roles.GroupBy(x => x.Key.InterfaceUri, x => x.Value).Where(x => x.Count() > 1))
                _problem.AtMostOne(roles.SelectMany(x => x.Candidates).Select(LitFor));
        }

        /// <summary>
        /// Returns the literal indicating that a specific command of a candidate is active. Queues the command for encoding on first use.
        /// </summary>
        private Literal<NodeKey> CommandLitFor(SelectionCandidate candidate, string commandName)
        {
            var literal = Literal.Of<NodeKey>(new CommandNode(candidate, commandName));
            if (_encodedCommands.Add((candidate, commandName)))
            {
                _problem.AddVariable(new CommandNode(candidate, commandName));
                _problem.Implies(literal, LitFor(candidate));
                _commandQueue.Enqueue((candidate, commandName));
            }
            return literal;
        }

        /// <summary>
        /// Ensures that if <paramref name="parent"/> is active and one of the <paramref name="candidates"/> is selected, then the command is active on that candidate.
        /// </summary>
        private void EncodeCommandUse(Literal<NodeKey> parent, IEnumerable<SelectionCandidate> candidates, string commandName)
        {
            foreach (var candidate in candidates)
            {
                if (candidate.Implementation.ContainsCommand(commandName))
                    _problem.AddClause(parent.Negate(), LitFor(candidate).Negate(), CommandLitFor(candidate, commandName));
                else
                    _problem.AddClause(parent.Negate(), LitFor(candidate).Negate());
            }
        }

        private RoleData VisitRole(Requirements reqs)
        {
            var key = new RoleKey(reqs.InterfaceUri, reqs.Source);
            if (_roles.TryGetValue(key, out var existing)) return existing;

            // Use a baseline requirements with no command and no dependency-specific version restriction so we capture every candidate of the interface that's broadly suitable. Per-dependency filtering is applied via clauses, not via the candidate set.
            var baseline = Require(reqs.InterfaceUri, command: "", reqs.Source);
            var candidates = CandidateProvider.GetSortedCandidates(baseline)
                .Where(c => c.IsSuitable)
                .ToList();

            var role = new RoleData
            {
                BaselineRequirements = baseline,
                Candidates = candidates
            };
            _roles[key] = role;

            foreach (var candidate in candidates)
            {
                _problem.AddVariable(new ImplNode(candidate));
                _candidateRole[candidate] = role;
            }

            if (candidates.Count > 1)
                role.AtMostOne = _problem.AtMostOne(candidates.Select(LitFor));

            // Bind each architecture-specific candidate to its CPU group.
            foreach (var candidate in candidates)
            {
                if (candidate.Implementation.Architecture.Cpu.GetGroup() is { } group)
                {
                    _cpuGroups.Add(group);
                    _problem.AddVariable(new CpuGroupNode(group));
                    _problem.Implies(LitFor(candidate), Literal.Of<NodeKey>(new CpuGroupNode(group)));
                }
            }

            _encodingQueue.Enqueue(key);
            return role;
        }

        private void EncodeCandidateImplLevel(SelectionCandidate candidate, Requirements roleReqs)
        {
            var candidateLit = LitFor(candidate);
            var impl = candidate.Implementation;

            foreach (var dependency in impl.Dependencies.Where(x => x.IsApplicable(roleReqs)))
                EncodeDependency(candidateLit, dependency);
            foreach (var restriction in impl.Restrictions.Where(x => x.IsApplicable(roleReqs)))
                EncodeRestriction(candidateLit, restriction);
            foreach (var binding in impl.Bindings.OfType<ExecutableInBinding>())
                EncodeSelfBinding(candidateLit, candidate, binding);
        }

        private void EncodeCandidateCommand(SelectionCandidate candidate, string commandName)
        {
            if (candidate.Implementation[commandName] is not {} command) return;

            // Only apply the requirements of the command if it is actually used, rather than whenever the candidate is selected.
            var commandLit = CommandLitFor(candidate, commandName);
            var roleReqs = _candidateRole[candidate].BaselineRequirements;

            if (command.Runner != null) EncodeRunner(commandLit, command.Runner);
            foreach (var dependency in command.Dependencies.Where(x => x.IsApplicable(roleReqs)))
                EncodeDependency(commandLit, dependency);
            foreach (var restriction in command.Restrictions.Where(x => x.IsApplicable(roleReqs)))
                EncodeRestriction(commandLit, restriction);
            foreach (var binding in command.Bindings.OfType<ExecutableInBinding>())
                EncodeSelfBinding(commandLit, candidate, binding);
        }

        private void EncodeDependency(Literal<NodeKey> parent, Dependency dependency)
        {
            var requirements = Require(dependency.InterfaceUri, command: "", dependency.Source);
            requirements.Distributions.Add(dependency.Distributions);
            if (dependency.Versions != null) requirements.AddRestriction(dependency.InterfaceUri, dependency.Versions);

            var depRole = VisitRole(requirements);
            var matching = depRole.Candidates.Where(c => MatchesRequirements(c, requirements)).ToList();

            if (dependency.Importance == Importance.Essential)
                _problem.AddClause([parent.Negate(), ..matching.Select(LitFor)]);

            // Violator exclusion (applies for both Essential and Recommended deps).
            foreach (var violator in depRole.Candidates.Except(matching))
                _problem.AddClause(parent.Negate(), LitFor(violator).Negate());

            // ExecutableInBindings on the dependency require specific commands on the chosen dependency candidate.
            foreach (var binding in dependency.Bindings.OfType<ExecutableInBinding>())
            {
                string bindingCommand = binding.Command ?? Command.NameRun;
                if (dependency.Importance == Importance.Essential)
                    _problem.AddClause([parent.Negate(), ..matching.Where(c => c.Implementation.ContainsCommand(bindingCommand)).Select(c => CommandLitFor(c, bindingCommand))]);

                // A recommended dependency may be left unselected, but a candidate without the bound command must never be selected for it.
                EncodeCommandUse(parent, matching, bindingCommand);
            }
        }

        private void EncodeRestriction(Literal<NodeKey> parent, Restriction restriction)
        {
            var depReqs = Require(restriction.InterfaceUri, command: "");
            depReqs.Distributions.Add(restriction.Distributions);
            if (restriction.Versions != null) depReqs.AddRestriction(restriction.InterfaceUri, restriction.Versions);

            var depRole = VisitRole(depReqs);

            // <restricts> doesn't require selection: it only excludes violators when this candidate is selected.
            foreach (var violator in depRole.Candidates.Where(c => !MatchesRequirements(c, depReqs)))
                _problem.AddClause(parent.Negate(), LitFor(violator).Negate());
        }

        private void EncodeRunner(Literal<NodeKey> parent, Runner runner)
        {
            // A <runner> on a command is essentially a dependency on a specific command of the runner interface.
            string runnerCommand = runner.Command ?? Command.NameRun;
            var runnerReqs = Require(runner.InterfaceUri, command: runnerCommand, runner.Source);
            runnerReqs.Distributions.Add(runner.Distributions);
            if (runner.Versions != null)
                runnerReqs.AddRestriction(runner.InterfaceUri, runner.Versions);

            var role = VisitRole(runnerReqs);
            var matching = role.Candidates.Where(c => MatchesRequirements(c, runnerReqs)).ToList();

            _problem.AddClause([parent.Negate(), ..matching.Select(c => CommandLitFor(c, runnerCommand))]);

            foreach (var violator in role.Candidates.Except(matching))
                _problem.AddClause(parent.Negate(), LitFor(violator).Negate());
        }

        private void EncodeSelfBinding(Literal<NodeKey> parent, SelectionCandidate candidate, ExecutableInBinding binding)
            => EncodeCommandUse(parent, [candidate], binding.Command ?? Command.NameRun);

        // Walks the frontier between decided and undecided roles in the dependency tree from the root, then returns the best-undecided candidate of the most-constrained role (fewest remaining candidates). This matches the "best version for elements further up the dependency chain" heuristic from BacktrackingSolver / OCaml: a role that constrains another (e.g. via a version range on a transitive dep) ends up with fewer remaining candidates, so it gets picked first — locking in its best version before downstream choices over-constrain it.
        private Literal<NodeKey>? Decide()
        {
            RoleData? bestRole = null;
            int bestCount = int.MaxValue;
            CollectFrontier(new(_rootRequirements.InterfaceUri, _rootRequirements.Source), new HashSet<RoleKey>(), ref bestRole, ref bestCount);
            return bestRole == null ? null : BestUndecidedFor(bestRole);
        }

        private Literal<NodeKey>? BestUndecidedFor(RoleData role)
        {
            if (role.AtMostOne != null) return role.AtMostOne.BestUndecided();
            if (role.Candidates.Count == 1)
            {
                var only = LitFor(role.Candidates[0]);
                if (_problem.GetValue(only) is null) return only;
            }
            return null;
        }

        private int UndecidedCount(RoleData role)
        {
            int count = 0;
            foreach (var candidate in role.Candidates)
                if (_problem.GetValue(LitFor(candidate)) is null) count++;
            return count;
        }

        private void CollectFrontier(RoleKey key, HashSet<RoleKey> seen, ref RoleData? bestRole, ref int bestCount)
        {
            if (!seen.Add(key)) return;
            if (!_roles.TryGetValue(key, out var role)) return;

            if (BestUndecidedFor(role) != null)
            {
                int count = UndecidedCount(role);
                if (count < bestCount) { bestCount = count; bestRole = role; }
                return; // role itself is on the frontier; don't reach past it into transitive deps
            }

            if (role.Candidates.FirstOrDefault(c => _problem.GetValue(LitFor(c)) == true) is not { } selected) return;

            foreach (var dependency in selected.Implementation.Dependencies.Where(x => x.IsApplicable(role.BaselineRequirements)))
                CollectFrontier(KeyFor(dependency), seen, ref bestRole, ref bestCount);

            foreach (var command in selected.Implementation.Commands.Where(x => _problem.GetValue(Literal.Of<NodeKey>(new CommandNode(selected, x.Name))) == true))
            {
                if (command.Runner != null)
                    CollectFrontier(KeyFor(command.Runner), seen, ref bestRole, ref bestCount);
                foreach (var dependency in command.Dependencies.Where(x => x.IsApplicable(role.BaselineRequirements)))
                    CollectFrontier(KeyFor(dependency), seen, ref bestRole, ref bestCount);
            }
        }

        private RoleKey KeyFor(Dependency dependency)
            => new(dependency.InterfaceUri, NeedsSource(dependency.InterfaceUri, dependency.Source));

        private void ExtractSelections(Model<NodeKey> model, Requirements rootRequirements)
        {
            Visit(new SolverDemand(rootRequirements, CandidateProvider));

            void Visit(SolverDemand demand)
            {
                var iface = demand.Requirements.InterfaceUri;
                if (!_roles.TryGetValue(new(iface, demand.Requirements.Source), out var role)) return;
                var selectedCandidate = role.Candidates.FirstOrDefault(c => model[new ImplNode(c)] == true);
                if (selectedCandidate == null) return; // recommended dependency with no selection -> skip

                ImplementationSelection sel;
                if (Selections.GetImplementation(iface) is {} existing)
                {
                    if (existing.ContainsCommand(demand.Requirements.Command ?? Command.NameRun))
                        return; // already processed this iface for this command -> break cycles
                    existing.AddCommand(demand.Requirements, from: CandidateProvider.LookupOriginalImplementation(existing));
                    sel = existing;
                }
                else
                {
                    sel = selectedCandidate.ToSelection(demand.Requirements, allCandidates: role.Candidates);
                    Selections.Implementations.Add(sel);
                }

                foreach (var sub in DemandsFor(sel, demand.Requirements))
                    Visit(sub);
            }
        }

        private static Literal<NodeKey> LitFor(SelectionCandidate candidate)
            => Literal.Of<NodeKey>(new ImplNode(candidate));

        /// <summary>
        /// Checks whether <paramref name="candidate"/> satisfies the command, version and distribution restrictions captured in <paramref name="requirements"/>.
        /// </summary>
        private static bool MatchesRequirements(SelectionCandidate candidate, Requirements requirements)
        {
            if (!string.IsNullOrEmpty(requirements.Command)
             && !candidate.Implementation.ContainsCommand(requirements.Command))
                return false;

            if (requirements.ExtraRestrictions.TryGetValue(requirements.InterfaceUri, out var range)
             && !range.Match(candidate.Version))
                return false;

            if (requirements.Distributions.Count > 0)
            {
                string candidateDist = (candidate.Implementation as ExternalImplementation)?.Distribution ?? Restriction.DistributionZeroInstall;
                if (!requirements.Distributions.Contains(candidateDist)) return false;
            }

            return true;
        }
    }
}
