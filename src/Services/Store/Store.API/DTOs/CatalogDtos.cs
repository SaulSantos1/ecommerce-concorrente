namespace Store.API.DTOs;

/// <summary>
/// DTO de resposta para consulta de catálogo (RF01).
/// </summary>
public record ProductResponse(
    Guid Id,
    string Name,
    string Description,
    string Origin,
    string Notes,
    decimal Price,
    string ImageUrl,
    int StockQuantity,
    bool IsAvailable
);
