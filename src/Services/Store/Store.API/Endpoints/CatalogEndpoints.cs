namespace Store.API.Endpoints;

using System.Diagnostics;
using Store.API.DTOs;
using Store.API.Instrumentation;
using Store.Domain.Repositories;

public static class CatalogEndpoints
{
    public static void MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/catalog")
                       .WithTags("Catalog");

        group.MapGet("/", async (IProductRepository repository, StoreMetricsTracker metrics, CancellationToken ct) =>
        {
            var sw = Stopwatch.StartNew();
            var products = await repository.GetAllAsync(ct);
            var response = products.Select(p => new ProductResponse(
                p.Id,
                p.Name,
                p.Description,
                p.Origin,
                p.Notes,
                p.Price,
                p.ImageUrl,
                p.StockQuantity,
                IsAvailable: p.StockQuantity > 0
            ));
            sw.Stop();
            metrics.RecordCatalogRequest(sw.Elapsed.TotalMilliseconds);

            return Results.Ok(response);
        })
        .WithName("GetCatalog")
        .WithSummary("Consulta os produtos ofertados e a disponibilidade remanescente (RF01)");

        group.MapGet("/{id:guid}", async (Guid id, IProductRepository repository, CancellationToken ct) =>
        {
            var product = await repository.GetByIdAsync(id, ct);
            if (product is null)
            {
                return Results.NotFound(new { error = $"Produto com ID {id} não foi encontrado." });
            }

            var response = new ProductResponse(
                product.Id,
                product.Name,
                product.Description,
                product.Origin,
                product.Notes,
                product.Price,
                product.ImageUrl,
                product.StockQuantity,
                IsAvailable: product.StockQuantity > 0
            );

            return Results.Ok(response);
        })
        .WithName("GetProductById")
        .WithSummary("Consulta um produto específico por ID");
    }
}
