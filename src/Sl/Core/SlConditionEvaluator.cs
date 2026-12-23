using System;
using System.Collections.Generic;
using IfYouGazeLongIntoAbyss3.Loot.Core;

namespace IfYouGazeLongIntoAbyss3.Sl.Core;

public readonly record struct SlConditionMatchResult(
    bool IsMatched,
    IReadOnlyList<int> MatchedDropIndices);

public static class SlConditionEvaluator
{
    public const int MaxClauses = 512;

    private sealed class Clause
    {
        public List<SlConditionNode> PositiveLeaves { get; } = new();
        public List<SlConditionNode> NegativeNodes { get; } = new();

        public Clause Clone()
        {
            var copy = new Clause();
            copy.PositiveLeaves.AddRange(PositiveLeaves);
            copy.NegativeNodes.AddRange(NegativeNodes);
            return copy;
        }
    }

    public static SlConditionMatchResult Evaluate(SlConditionNode? root, IReadOnlyList<LootDropEntry>? drops)
    {
        return EvaluateInternal(root, drops ?? Array.Empty<LootDropEntry>(), depth: 0);
    }

    public static bool MatchesLeaf(SlConditionNode leaf, LootDropEntry? drop)
    {
        if (leaf == null || drop == null)
        {
            return false;
        }

        string type = (leaf.Type ?? string.Empty).Trim().ToLowerInvariant();
        if (type == SlConditionTypes.EquipmentBag)
        {
            if (!drop.IsEquipmentBag)
            {
                return false;
            }

            bool rarityOk = leaf.RarityOp == SlRarityOperator.Exact
                ? drop.Rarity == leaf.Rarity
                : drop.Rarity >= leaf.Rarity;
            if (!rarityOk)
            {
                return false;
            }

            if (leaf.EquipmentTypes != null && leaf.EquipmentTypes.Count > 0)
            {
                if (!drop.EquipmentType.HasValue || !leaf.EquipmentTypes.Contains(drop.EquipmentType.Value))
                {
                    return false;
                }
            }

            if (leaf.MinBagRank.HasValue)
            {
                if (!drop.BagRank.HasValue || drop.BagRank.Value < leaf.MinBagRank.Value)
                {
                    return false;
                }
            }

            if (leaf.MaxBagRank.HasValue)
            {
                if (!drop.BagRank.HasValue || drop.BagRank.Value > leaf.MaxBagRank.Value)
                {
                    return false;
                }
            }

            return true;
        }

        if (type == SlConditionTypes.Item)
        {
            if (leaf.ContentIds == null || leaf.ContentIds.Count == 0)
            {
                return false;
            }

            if (leaf.ContentType.HasValue && drop.ContentType != leaf.ContentType.Value)
            {
                return false;
            }

            return leaf.ContentIds.Contains(drop.ContentId);
        }

        return false;
    }

    private static SlConditionMatchResult EvaluateInternal(
        SlConditionNode? root,
        IReadOnlyList<LootDropEntry> drops,
        int depth)
    {
        if (root == null || depth > SlRuleValidator.MaxDepth)
        {
            return new SlConditionMatchResult(false, Array.Empty<int>());
        }

        List<Clause>? clauses = ExpandToClauses(root, depth);
        if (clauses == null || clauses.Count == 0)
        {
            return new SlConditionMatchResult(false, Array.Empty<int>());
        }

        for (int i = 0; i < clauses.Count; i++)
        {
            if (TryMatchClause(clauses[i], drops, depth, out List<int> matchedIndices))
            {
                return new SlConditionMatchResult(true, matchedIndices);
            }
        }

        return new SlConditionMatchResult(false, Array.Empty<int>());
    }

    private static List<Clause>? ExpandToClauses(SlConditionNode? node, int depth)
    {
        if (node == null || depth > SlRuleValidator.MaxDepth)
        {
            return null;
        }

        string type = (node.Type ?? string.Empty).Trim().ToLowerInvariant();
        switch (type)
        {
            case SlConditionTypes.EquipmentBag:
            case SlConditionTypes.Item:
            {
                if (node.MinCount < 1)
                {
                    return null;
                }

                var clause = new Clause();
                clause.PositiveLeaves.Add(node);
                return new List<Clause> { clause };
            }

            case SlConditionTypes.Not:
            {
                SlConditionNode? inner = node.Child;
                if (inner == null && node.Children != null && node.Children.Count > 0)
                {
                    inner = node.Children[0];
                }

                if (inner == null)
                {
                    return null;
                }

                var clause = new Clause();
                clause.NegativeNodes.Add(inner);
                return new List<Clause> { clause };
            }

            case SlConditionTypes.Or:
            {
                if (node.Children == null || node.Children.Count == 0)
                {
                    return null;
                }

                var result = new List<Clause>();
                for (int i = 0; i < node.Children.Count; i++)
                {
                    List<Clause>? childClauses = ExpandToClauses(node.Children[i], depth + 1);
                    if (childClauses == null)
                    {
                        continue;
                    }

                    for (int j = 0; j < childClauses.Count && result.Count < MaxClauses; j++)
                    {
                        result.Add(childClauses[j]);
                    }

                    if (result.Count >= MaxClauses)
                    {
                        break;
                    }
                }

                return result.Count > 0 ? result : null;
            }

            case SlConditionTypes.And:
            {
                if (node.Children == null || node.Children.Count == 0)
                {
                    return null;
                }

                var current = new List<Clause> { new() };
                for (int i = 0; i < node.Children.Count; i++)
                {
                    List<Clause>? childClauses = ExpandToClauses(node.Children[i], depth + 1);
                    if (childClauses == null || childClauses.Count == 0)
                    {
                        return null;
                    }

                    var next = new List<Clause>(Math.Min(MaxClauses, current.Count * childClauses.Count));
                    for (int a = 0; a < current.Count && next.Count < MaxClauses; a++)
                    {
                        for (int b = 0; b < childClauses.Count && next.Count < MaxClauses; b++)
                        {
                            Clause merged = current[a].Clone();
                            merged.PositiveLeaves.AddRange(childClauses[b].PositiveLeaves);
                            merged.NegativeNodes.AddRange(childClauses[b].NegativeNodes);
                            next.Add(merged);
                        }
                    }

                    current = next;
                }

                return current.Count > 0 ? current : null;
            }

            default:
                return null;
        }
    }

    private static bool TryMatchClause(
        Clause clause,
        IReadOnlyList<LootDropEntry> drops,
        int depth,
        out List<int> matchedDropIndices)
    {
        matchedDropIndices = new List<int>();

        for (int i = 0; i < clause.NegativeNodes.Count; i++)
        {
            SlConditionMatchResult negResult = EvaluateInternal(clause.NegativeNodes[i], drops, depth + 1);
            if (negResult.IsMatched)
            {
                return false;
            }
        }

        int leafCount = clause.PositiveLeaves.Count;
        if (leafCount == 0)
        {
            return true;
        }

        int dropCount = drops.Count;
        if (dropCount == 0)
        {
            return false;
        }

        long requiredFlow = 0;
        for (int j = 0; j < leafCount; j++)
        {
            requiredFlow += clause.PositiveLeaves[j].MinCount;
        }

        long totalSupply = 0;
        for (int i = 0; i < dropCount; i++)
        {
            LootDropEntry? drop = drops[i];
            if (drop != null && drop.Amount > 0)
            {
                totalSupply += drop.Amount;
            }
        }

        if (totalSupply < requiredFlow)
        {
            return false;
        }

        // Flow network (Edmonds-Karp) enforces Semantic A: each unit of drop.Amount
        // can satisfy at most one unit of demand across overlapping positive leaves in an AND clause.
        const int source = 0;
        int dropOffset = 1;
        int leafOffset = dropOffset + dropCount;
        int sink = leafOffset + leafCount;
        int nodeCount = sink + 1;

        var flow = new FlowNetwork(nodeCount);
        var sourceEdgeIndices = new int[dropCount];
        for (int i = 0; i < dropCount; i++)
        {
            sourceEdgeIndices[i] = -1;
            LootDropEntry? drop = drops[i];
            if (drop == null || drop.Amount <= 0)
            {
                continue;
            }

            long supply = drop.Amount;
            int dropNode = dropOffset + i;
            bool matchesAnyLeaf = false;

            for (int j = 0; j < leafCount; j++)
            {
                if (MatchesLeaf(clause.PositiveLeaves[j], drop))
                {
                    flow.AddEdge(dropNode, leafOffset + j, supply);
                    matchesAnyLeaf = true;
                }
            }

            if (matchesAnyLeaf)
            {
                sourceEdgeIndices[i] = flow.AddEdge(source, dropNode, supply);
            }
        }

        for (int j = 0; j < leafCount; j++)
        {
            flow.AddEdge(leafOffset + j, sink, clause.PositiveLeaves[j].MinCount);
        }

        long maxFlow = flow.ComputeMaxFlow(source, sink);
        if (maxFlow < requiredFlow)
        {
            return false;
        }

        for (int i = 0; i < dropCount; i++)
        {
            int edgeIndex = sourceEdgeIndices[i];
            if (edgeIndex >= 0 && flow.GetEdgeFlow(source, edgeIndex) > 0)
            {
                matchedDropIndices.Add(i);
            }
        }

        return true;
    }

    private sealed class FlowNetwork
    {
        private struct Edge
        {
            public int To;
            public int ReverseIndex;
            public long Capacity;
            public long OriginalCapacity;
        }

        private readonly List<Edge>[] _adj;

        public FlowNetwork(int nodeCount)
        {
            _adj = new List<Edge>[nodeCount];
            for (int i = 0; i < nodeCount; i++)
            {
                _adj[i] = new List<Edge>();
            }
        }

        public int AddEdge(int from, int to, long capacity)
        {
            int forwardIndex = _adj[from].Count;
            int backwardIndex = _adj[to].Count;
            _adj[from].Add(new Edge
            {
                To = to,
                ReverseIndex = backwardIndex,
                Capacity = capacity,
                OriginalCapacity = capacity
            });
            _adj[to].Add(new Edge
            {
                To = from,
                ReverseIndex = forwardIndex,
                Capacity = 0,
                OriginalCapacity = 0
            });
            return forwardIndex;
        }

        public long GetEdgeFlow(int from, int edgeIndex)
        {
            Edge edge = _adj[from][edgeIndex];
            return edge.OriginalCapacity - edge.Capacity;
        }

        public long ComputeMaxFlow(int source, int sink)
        {
            long totalFlow = 0;
            int n = _adj.Length;
            var parentNode = new int[n];
            var parentEdge = new int[n];
            var queue = new Queue<int>();

            while (true)
            {
                Array.Fill(parentNode, -1);
                parentNode[source] = source;
                queue.Clear();
                queue.Enqueue(source);

                while (queue.Count > 0 && parentNode[sink] == -1)
                {
                    int u = queue.Dequeue();
                    List<Edge> edges = _adj[u];
                    for (int i = 0; i < edges.Count; i++)
                    {
                        Edge e = edges[i];
                        if (e.Capacity > 0 && parentNode[e.To] == -1)
                        {
                            parentNode[e.To] = u;
                            parentEdge[e.To] = i;
                            queue.Enqueue(e.To);
                            if (e.To == sink)
                            {
                                break;
                            }
                        }
                    }
                }

                if (parentNode[sink] == -1)
                {
                    break;
                }

                long bottleneck = long.MaxValue;
                for (int v = sink; v != source; v = parentNode[v])
                {
                    Edge e = _adj[parentNode[v]][parentEdge[v]];
                    if (e.Capacity < bottleneck)
                    {
                        bottleneck = e.Capacity;
                    }
                }

                for (int v = sink; v != source; v = parentNode[v])
                {
                    int u = parentNode[v];
                    int ei = parentEdge[v];
                    Edge forward = _adj[u][ei];
                    Edge backward = _adj[v][forward.ReverseIndex];
                    forward.Capacity -= bottleneck;
                    backward.Capacity += bottleneck;
                    _adj[u][ei] = forward;
                    _adj[v][forward.ReverseIndex] = backward;
                }

                totalFlow += bottleneck;
            }

            return totalFlow;
        }
    }
}
