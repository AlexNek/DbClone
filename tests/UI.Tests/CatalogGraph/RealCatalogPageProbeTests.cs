using System.Globalization;

using DbClone.Application.Adapters;
using DbClone.Application.Interchange;
using DbClone.Application.Targets;

using DbClone.UI.Services.GraphAnalysis;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;

using Microsoft.Extensions.Logging;

using NSubstitute;

using Xunit.Abstractions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// A stored catalog read from disk is drawn by the shipped pipeline and its numbers are stated: the same analyzer,
/// the same engine, the same renderer the reader's window uses, with nothing switched off and no card a hand
/// carried. It records what a real catalog costs and how it lands; it judges nothing, because a picture a reader
/// is asked to accept is looked at before it is agreed to.
/// </summary>
/// <remarks>
/// The folder is never named in the source — a machine's catalog is not the repository's test data. Without
/// <see cref="CatalogVariable"/> set the probe has no input and writes that it recorded nothing, so the suite
/// stays hermetic on every machine and in CI.
/// </remarks>
[Collection("Graph quality characterization")]
[Trait("Speed", "Slow")]
public sealed class RealCatalogPageProbeTests(ITestOutputHelper output)
{
    /// <summary>Names the stored catalog folder to draw.</summary>
    private const string CatalogVariable = "DBCLONE_REAL_CATALOG";

    /// <summary>Names the folder the drawn document is written to.</summary>
    private const string PageVariable = "DBCLONE_REAL_CATALOG_PAGE";

    [Fact]
    public async Task A_catalog_read_from_disk_is_drawn_by_the_shipped_pipeline_and_its_numbers_are_stated()
    {
        var folder = Environment.GetEnvironmentVariable(CatalogVariable);
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            output.WriteLine("real catalog: no folder is named, nothing recorded");
            return;
        }

        var view = await Service().ReadGraphAsync(folder, CancellationToken.None);
        var built = new RelationshipDocumentBuilder(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer())
            .Build(view);
        var page = GraphRenderedDocument.Parse(built.Document!.Html);
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        output.WriteLine(string.Join(" | ",
            "real", name, built.IsRough, built.IsDegraded, built.Facts!.Arrangement, built.Facts.Crossings,
            built.Facts.RankViolations, $"{built.Facts.Tables} tables | {built.Facts.Relations} relations",
            $"{built.Facts.ClusteredComponents}/{built.Facts.Clusters}",
            $"{built.Facts.Width.ToString("F1", CultureInfo.InvariantCulture)} x"
            + $" {built.Facts.Height.ToString("F1", CultureInfo.InvariantCulture)}"));
        output.WriteLine(string.Join(" | ",
            "page", page.PaintedCards, page.PaintedRelations, page.Crossings, page.AllCrossings,
            page.HiddenRelations, page.MergedPortMarks, page.LabelsOnCards, page.Occlusions));

        var outFolder = Environment.GetEnvironmentVariable(PageVariable);
        if (!string.IsNullOrWhiteSpace(outFolder))
        {
            Directory.CreateDirectory(outFolder);
            File.WriteAllText(Path.Combine(outFolder, name + "-auto.html"), built.Document.Html);
            output.WriteLine($"real catalog: {name}-auto.html written to {outFolder}");
        }
    }

    /// <summary>The catalog reader the workflow uses; the adapter is never asked for a connection here.</summary>
    private static InterchangeService Service()
    {
        var catalog = Substitute.For<IAdapterCatalog>();

        return new InterchangeService(new DatabaseTargetFactory(catalog), Substitute.For<ILogger<InterchangeService>>());
    }
}
