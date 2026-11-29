// --------------------------------------------------------------------------------------------------------------------
// <copyright file="ImpactPropagator.cs" company="Sundews">
// Copyright (c) Sundews. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// --------------------------------------------------------------------------------------------------------------------

namespace Sundew.ChangeAnalysis.Impact.Analysis;

using System.Collections.Generic;
using System.Threading;

/// <summary>
/// Spreads the impact of changes through the dependencies of the code base: from the nodes that the changes affect to everything that depends on them.
/// </summary>
internal static class ImpactPropagator
{
    /// <summary>
    /// Finds the nodes that are impacted by the specified changes.
    /// </summary>
    /// <param name="changes">The changes.</param>
    /// <param name="model">The model of the code base, which adds the dependencies of the projects as they are needed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The impact of every impacted node. A node is reached breadth first, so its impact is the first step of a shortest path to a change.</returns>
    public static Dictionary<int, Impact> Propagate(IReadOnlyList<ResolvedChange> changes, CodeBaseModel model, CancellationToken cancellationToken)
    {
        var impacts = new Dictionary<int, Impact>();
        var impactedNodes = new Queue<int>();
        for (var index = 0; index < changes.Count; index++)
        {
            if (impacts.TryAdd(changes[index].Node, new Impact.Changed(index)))
            {
                impactedNodes.Enqueue(changes[index].Node);
            }
        }

        while (impactedNodes.TryDequeue(out var node))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!model.IsAssembly(node))
            {
                // Only the projects that reference an assembly depend on it as a whole, which is known without looking at their code.
                model.EnsureDependentsAreIndexed(model.GetId(node).Assembly, cancellationToken);
                if (model.TryGetRedirect(node, out var target))
                {
                    // The node was reached before its project told that it has no declaration of its own: its type stands in for it.
                    if (impacts.TryAdd(target, impacts[node]))
                    {
                        impactedNodes.Enqueue(target);
                    }

                    continue;
                }
            }

            foreach (var dependency in model.GetDependents(node))
            {
                var dependent = model.Resolve(dependency.Dependent);
                if (impacts.TryAdd(dependent, new Impact.Dependent(node, dependency.Kind)))
                {
                    impactedNodes.Enqueue(dependent);
                }
            }
        }

        return impacts;
    }
}
