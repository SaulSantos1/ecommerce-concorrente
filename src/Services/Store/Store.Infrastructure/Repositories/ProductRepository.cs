namespace Store.Infrastructure.Repositories;

using Dapper;
using Store.Domain.Entities;
using Store.Domain.Repositories;
using Store.Infrastructure.Data;

public class ProductRepository : IProductRepository
{
    private readonly IDbConnectionFactory _connectionFactory;

    static ProductRepository()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public ProductRepository(IDbConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory ?? throw new ArgumentNullException(nameof(connectionFactory));
    }

    public async Task<IReadOnlyList<Product>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 
                id, 
                name, 
                description, 
                origin, 
                notes, 
                price, 
                image_url, 
                stock_quantity, 
                created_at, 
                updated_at
            FROM products
            ORDER BY price ASC;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var products = await connection.QueryAsync<Product>(new CommandDefinition(sql, cancellationToken: cancellationToken));
        return products.AsList();
    }

    public async Task<Product?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT 
                id, 
                name, 
                description, 
                origin, 
                notes, 
                price, 
                image_url, 
                stock_quantity, 
                created_at, 
                updated_at
            FROM products
            WHERE id = @Id;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<Product>(new CommandDefinition(sql, new { Id = id }, cancellationToken: cancellationToken));
    }

    public async Task<bool> TryReserveStockAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        // RF02: Reserva de estoque por instrução condicional atômica no banco relacional
        // Apenas decrementa se houver estoque positivo, evitando overbooking em nível de banco
        const string sql = """
            UPDATE products
            SET stock_quantity = stock_quantity - 1,
                updated_at = NOW()
            WHERE id = @ProductId AND stock_quantity > 0;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        var rowsAffected = await connection.ExecuteAsync(new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
        return rowsAffected > 0;
    }

    public async Task ReleaseStockAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        // Compensação: devolve 1 unidade ao estoque disponível (RN06)
        const string sql = """
            UPDATE products
            SET stock_quantity = stock_quantity + 1,
                updated_at = NOW()
            WHERE id = @ProductId;
        """;

        await using var connection = await _connectionFactory.CreateOpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new { ProductId = productId }, cancellationToken: cancellationToken));
    }
}
