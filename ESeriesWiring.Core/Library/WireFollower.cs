using ESeriesWiring.Core.Diagrams;
using ESeriesWiring.Core.Vehicles;
using ESeriesWiring.Core.Wds;

namespace ESeriesWiring.Core.Library;

/// <summary>Another diagram of the car in which a wire goes on, or is drawn again.</summary>
/// <param name="Through">The points both diagrams have: there the wire is the same.</param>
/// <param name="LeadsTo">The components it comes to there that the first diagram does not have on this wire.</param>
public sealed record WireContinuation(WdsNode Node, IReadOnlyList<WireJoint> Through, IReadOnlyList<string> LeadsTo);

/// <summary>Follows a wire from one diagram to the others: plug connections and splices have the same code in all of them, and the wire has the same colour.</summary>
public static class WireFollower
{
    /// <summary>The ones that lead somewhere new come first, and a pin says more than a splice that many wires share.</summary>
    public static IReadOnlyList<WireContinuation> Follow(WiringLibrary library, CarCatalog car, VehicleFilter filter, string docKey, Wire wire, CancellationToken cancel = default)
    {
        var known = ComponentsOf(wire).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidates = wire.Joints.Keys.Select(j => j.Code).Distinct().SelectMany(code => car.DiagramsWith(code, filter)).DistinctBy(n => n.DocKey)
            .Where(n => !n.DocKey!.Equals(docKey, StringComparison.OrdinalIgnoreCase)).ToList();
        return candidates.AsParallel().AsOrdered().WithCancellation(cancel).Select(Look).OfType<WireContinuation>().ToList()
            .OrderBy(c => c.LeadsTo.Count == 0).ThenBy(c => c.Through.All(j => j.Pin == null)).ThenBy(c => c.Node.Name, StringComparer.OrdinalIgnoreCase).ToList();

        WireContinuation? Look(WdsNode node)
        {
            var versions = library.GetVersions(node.DocKey!);
            if ((versions.FirstOrDefault(v => v.Edition == car.Edition) ?? versions.FirstOrDefault()) is not { } version)
                return null;
            IReadOnlyList<Wire> wires;
            try
            {
                wires = WireMap.Of(library.ReadDiagram(version)).Wires;
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or InvalidDataException)
            {
                // One damaged diagram must not hide the others
                return null;
            }
            var same = wires.Select(w => (Wire: w, Through: wire.SharedWith(w))).Where(w => w.Through.Count > 0).ToList();
            return same.Count == 0 ? null : new WireContinuation(node, same.SelectMany(w => w.Through).Distinct().ToList(),
                same.SelectMany(w => ComponentsOf(w.Wire)).Where(c => !known.Contains(c)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }

    static IEnumerable<string> ComponentsOf(Wire wire) => wire.Stops.Where(s => s.Kind == WireStopKind.Component).Select(s => s.Code).OfType<string>();
}
