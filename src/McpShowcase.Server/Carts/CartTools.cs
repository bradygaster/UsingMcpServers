using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Carts;

/// <summary>
/// Cross-call state without protocol sessions: <c>cart_create</c> mints a handle, and the other tools take it as
/// an ordinary argument. The model has to carry the handle from one call to the next.
/// </summary>
[McpServerToolType]
public sealed class CartTools(CartStore store, ILogger<CartTools> logger)
{
    /// <summary>Identity used when the server runs without the protected profile (see docs/copilot-behavior/authorization.md).</summary>
    public const string AnonymousOwner = "anonymous";

    [McpServerTool(Name = "cart_create", UseStructuredContent = true)]
    [Description("Creates an empty shopping cart and returns its cartId. Pass that cartId to cart_add_item and cart_view.")]
    public Cart Create(RequestContext<CallToolRequestParams> context)
    {
        var cart = store.Create(Owner(context));
        logger.LogInformation("cart_create cartId={CartId} owner={Owner}", cart.CartId, Owner(context));
        return cart;
    }

    [McpServerTool(Name = "cart_add_item", UseStructuredContent = true)]
    [Description("Adds a quantity of a product to a cart created by cart_create and returns the updated cart.")]
    public Cart AddItem(
        RequestContext<CallToolRequestParams> context,
        [Description("The cartId returned by cart_create.")] string cartId,
        [Description("Product SKU, for example 'MUG-001'.")] string sku,
        [Description("How many to add (1-99).")] int quantity = 1)
    {
        logger.LogInformation("cart_add_item cartId={CartId} sku={Sku} quantity={Quantity}", cartId, sku, quantity);
        return store.AddItem(cartId, Owner(context), sku, quantity);
    }

    [McpServerTool(Name = "cart_view", ReadOnly = true, UseStructuredContent = true)]
    [Description("Returns the items in a cart created by cart_create.")]
    public Cart View(
        RequestContext<CallToolRequestParams> context,
        [Description("The cartId returned by cart_create.")] string cartId)
    {
        logger.LogInformation("cart_view cartId={CartId}", cartId);
        return store.Get(cartId, Owner(context));
    }

    private static string Owner(RequestContext<CallToolRequestParams> context) =>
        context.User?.FindFirst("sub")?.Value ?? AnonymousOwner;
}
