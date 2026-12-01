using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;

namespace McpShowcase.Server.Carts;

public sealed record CartItem(string Sku, int Quantity);

public sealed record Cart(string CartId, DateTimeOffset ExpiresAt, IReadOnlyList<CartItem> Items);

/// <summary>
/// SQLite-backed store for server-minted cart handles. Each handle is bound to the identity that created it
/// and expires after a fixed lifetime. Because state lives in the database rather than in a protocol session,
/// a handle keeps working across server restarts and across any number of HTTP connections.
/// </summary>
public sealed class CartStore
{
    public const string HandlePrefix = "cart_";

    private readonly string _connectionString;
    private readonly TimeSpan _lifetime;
    private readonly TimeProvider _time;
    private int _initialized;

    public CartStore(string connectionString, TimeSpan lifetime, TimeProvider time)
    {
        _connectionString = connectionString;
        _lifetime = lifetime;
        _time = time;
    }

    public Cart Create(string owner)
    {
        var cart = new Cart(HandlePrefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)), _time.GetUtcNow() + _lifetime, []);
        using var connection = Open();
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO carts (id, owner, expires_at) VALUES ($id, $owner, $expires)";
        insert.Parameters.AddWithValue("$id", cart.CartId);
        insert.Parameters.AddWithValue("$owner", owner);
        insert.Parameters.AddWithValue("$expires", cart.ExpiresAt.ToUnixTimeMilliseconds());
        insert.ExecuteNonQuery();
        return cart;
    }

    public Cart AddItem(string cartId, string owner, string sku, int quantity)
    {
        if (string.IsNullOrWhiteSpace(sku))
        {
            throw new McpException("sku must not be empty.");
        }

        if (quantity is < 1 or > 99)
        {
            throw new McpException("quantity must be between 1 and 99.");
        }

        using var connection = Open();
        Authorize(connection, cartId, owner);
        using var upsert = connection.CreateCommand();
        upsert.CommandText = """
            INSERT INTO cart_items (cart_id, sku, quantity) VALUES ($id, $sku, $quantity)
            ON CONFLICT (cart_id, sku) DO UPDATE SET quantity = quantity + excluded.quantity
            """;
        upsert.Parameters.AddWithValue("$id", cartId);
        upsert.Parameters.AddWithValue("$sku", sku.Trim());
        upsert.Parameters.AddWithValue("$quantity", quantity);
        upsert.ExecuteNonQuery();
        return Read(connection, cartId);
    }

    public Cart Get(string cartId, string owner)
    {
        using var connection = Open();
        Authorize(connection, cartId, owner);
        return Read(connection, cartId);
    }

    private void Authorize(SqliteConnection connection, string cartId, string owner)
    {
        if (!cartId.StartsWith(HandlePrefix, StringComparison.Ordinal))
        {
            throw new McpException($"'{cartId}' is not a cart handle. Call cart_create and pass the cartId it returns.");
        }

        using var select = connection.CreateCommand();
        select.CommandText = "SELECT owner, expires_at FROM carts WHERE id = $id";
        select.Parameters.AddWithValue("$id", cartId);
        using var reader = select.ExecuteReader();

        // A handle owned by someone else is reported exactly like an unknown one, so handles can't be probed.
        if (!reader.Read() || reader.GetString(0) != owner)
        {
            throw new McpException($"Cart '{cartId}' was not found. Call cart_create to start a new cart.");
        }

        if (DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1)) <= _time.GetUtcNow())
        {
            throw new McpException($"Cart '{cartId}' has expired. Call cart_create to start a new cart.");
        }
    }

    private static Cart Read(SqliteConnection connection, string cartId)
    {
        using var select = connection.CreateCommand();
        select.CommandText = """
            SELECT c.expires_at, i.sku, i.quantity FROM carts c
            LEFT JOIN cart_items i ON i.cart_id = c.id
            WHERE c.id = $id ORDER BY i.sku
            """;
        select.Parameters.AddWithValue("$id", cartId);
        using var reader = select.ExecuteReader();
        var items = new List<CartItem>();
        long expires = 0;
        while (reader.Read())
        {
            expires = reader.GetInt64(0);
            if (!reader.IsDBNull(1))
            {
                items.Add(new CartItem(reader.GetString(1), reader.GetInt32(2)));
            }
        }

        return new Cart(cartId, DateTimeOffset.FromUnixTimeMilliseconds(expires), items);
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        if (Interlocked.Exchange(ref _initialized, 1) == 0)
        {
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS carts (id TEXT PRIMARY KEY, owner TEXT NOT NULL, expires_at INTEGER NOT NULL);
                CREATE TABLE IF NOT EXISTS cart_items (
                    cart_id TEXT NOT NULL REFERENCES carts (id), sku TEXT NOT NULL, quantity INTEGER NOT NULL,
                    PRIMARY KEY (cart_id, sku));
                """;
            create.ExecuteNonQuery();
        }

        return connection;
    }
}
