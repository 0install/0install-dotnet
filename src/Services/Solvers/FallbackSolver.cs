// Copyright Bastian Eicher et al.
// Licensed under the GNU Lesser Public License

using ZeroInstall.Model.Selection;
using ZeroInstall.Store.Trust;

namespace ZeroInstall.Services.Solvers;

/// <summary>
/// Wraps two solvers always passing requests to the primary one initially and falling back to secondary one should the primary one fail.
/// </summary>
/// <param name="primarySolver">The solver to run initially.</param>
/// <param name="secondarySolver">The solver to fall back to should <paramref name="primarySolver"/> fail.</param>
/// <remarks>This class is immutable and thread-safe.</remarks>
public sealed class FallbackSolver(ISolver primarySolver, ISolver secondarySolver) : ISolver
{
    /// <inheritdoc/>
    public Selections Solve(Requirements requirements)
    {
        Selections Handle(Exception ex)
        {
            Log.Info("Primary solver failed, falling back to secondary solver", ex);

            try
            {
                return secondarySolver.Solve(requirements);
            }
            catch (Exception ex2) when (IsFeedProblem(ex2))
            {
                Log.Info("Secondary solver failed to load a feed", ex2);
                throw ex.Rethrow(); // Report the original problem instead of the secondary solver's feed problem
            }
        }

        try
        {
            return primarySolver.Solve(requirements);
        }
        // Feed problems may only affect optional feeds, so the secondary solver may still find a solution
        catch (Exception ex) when (ex is SolverException or NotSupportedException || IsFeedProblem(ex))
        {
            return Handle(ex);
        }
    }

    /// <summary>
    /// Determines whether an exception indicates that a feed could not be downloaded, parsed or trusted.
    /// </summary>
    /// <seealso cref="ISelectionCandidateProvider.FailedFeeds"/>
    private static bool IsFeedProblem(Exception ex)
        => ex is WebException or InvalidDataException or SignatureException;
}
