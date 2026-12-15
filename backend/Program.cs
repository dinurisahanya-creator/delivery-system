using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["JwtKey"]!));
builder.Services.AddDbContext<Db>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Db")));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new() { IssuerSigningKey = key, ValidateIssuer = false, ValidateAudience = false, RoleClaimType = "role" };
});
builder.Services.AddAuthorization();
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

var hasher = new PasswordHasher<User>();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Db>();
    db.Database.EnsureCreated();
    // adds the image column to a database created by the earlier version
    db.Database.ExecuteSqlRaw("""ALTER TABLE products ADD COLUMN IF NOT EXISTS "Image" text""");
    if (!db.Users.Any(u => u.Role == "admin"))
    {
        var a = new User { Name = "Admin", Email = app.Configuration["Admin:Email"]!, Role = "admin" };
        a.PasswordHash = hasher.HashPassword(a, app.Configuration["Admin:Password"]!);
        db.Users.Add(a);
        db.SaveChanges();
    }
}

static int Id(ClaimsPrincipal p) => int.Parse(p.FindFirst("id")!.Value);
static Microsoft.AspNetCore.Authorization.AuthorizeAttribute Role(string r) => new() { Roles = r };
object Session(User u) => new
{
    u.Name, u.Role,
    Token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Subject = new ClaimsIdentity([new Claim("id", u.Id.ToString()), new Claim("role", u.Role)]),
        Expires = DateTime.UtcNow.AddHours(8),
        SigningCredentials = new(key, SecurityAlgorithms.HmacSha256)
    })
};

var api = app.MapGroup("/api");

api.MapPost("/auth/register", async (Register r, Db db) =>
{
    if (r.Role is not ("customer" or "store" or "rider")) return Results.BadRequest("Invalid role");
    if (string.IsNullOrWhiteSpace(r.Name) || string.IsNullOrWhiteSpace(r.Email) || r.Password is not { Length: >= 6 })
        return Results.BadRequest("Name, email and a password of 6+ characters are required");
    var email = r.Email.Trim().ToLower();
    if (await db.Users.AnyAsync(u => u.Email == email)) return Results.BadRequest("Email already used");
    var user = new User { Name = r.Name, Email = email, Role = r.Role };
    user.PasswordHash = hasher.HashPassword(user, r.Password);
    db.Users.Add(user);
    await db.SaveChangesAsync();
    if (r.Role == "store") { db.Stores.Add(new Store { OwnerId = user.Id, Name = r.Name }); await db.SaveChangesAsync(); }
    return Results.Ok(Session(user));
});

api.MapPost("/auth/login", async (Login r, Db db) =>
{
    var u = await db.Users.FirstOrDefaultAsync(x => x.Email == (r.Email ?? "").Trim().ToLower());
    return u is null || hasher.VerifyHashedPassword(u, u.PasswordHash, r.Password ?? "") == PasswordVerificationResult.Failed
        ? Results.BadRequest("Wrong email or password") : Results.Ok(Session(u));
});

api.MapGet("/stores", (Db db) => db.Stores.ToListAsync());
api.MapGet("/stores/{id:int}/products", (int id, Db db) => db.Products.Where(p => p.StoreId == id).OrderBy(p => p.Id).ToListAsync());

api.MapGet("/my-products", async (ClaimsPrincipal me, Db db) =>
{
    var uid = Id(me);
    var s = await db.Stores.FirstAsync(x => x.OwnerId == uid);
    return await db.Products.Where(p => p.StoreId == s.Id).OrderBy(p => p.Id).ToListAsync();
}).RequireAuthorization(Role("store"));

api.MapPost("/products", async (ProductInput r, ClaimsPrincipal me, Db db) =>
{
    if (string.IsNullOrWhiteSpace(r.Name) || r.Price <= 0) return Results.BadRequest("Enter a name and a price");
    if (r.Image is not null && (!r.Image.StartsWith("data:image/") || r.Image.Length > 500_000)) return Results.BadRequest("Choose a smaller image");
    var uid = Id(me);
    var s = await db.Stores.FirstAsync(x => x.OwnerId == uid);
    db.Products.Add(new Product { StoreId = s.Id, Name = r.Name, Price = r.Price, Image = r.Image });
    await db.SaveChangesAsync();
    return Results.Ok();
}).RequireAuthorization(Role("store"));

api.MapPut("/products/{id:int}", async (int id, ProductInput r, ClaimsPrincipal me, Db db) =>
{
    if (string.IsNullOrWhiteSpace(r.Name) || r.Price <= 0) return Results.BadRequest("Enter a name and a price");
    if (r.Image is not null && (!r.Image.StartsWith("data:image/") || r.Image.Length > 500_000)) return Results.BadRequest("Choose a smaller image");
    var uid = Id(me);
    var n = await db.Products.Where(p => p.Id == id && db.Stores.Any(s => s.Id == p.StoreId && s.OwnerId == uid))
        .ExecuteUpdateAsync(x => x.SetProperty(p => p.Name, r.Name).SetProperty(p => p.Price, r.Price).SetProperty(p => p.Image, p => r.Image ?? p.Image));
    return n == 1 ? Results.Ok() : Results.NotFound();
}).RequireAuthorization(Role("store"));

api.MapDelete("/products/{id:int}", async (int id, ClaimsPrincipal me, Db db) =>
{
    var uid = Id(me);
    var n = await db.Products.Where(p => p.Id == id && db.Stores.Any(s => s.Id == p.StoreId && s.OwnerId == uid)).ExecuteDeleteAsync();
    return n == 1 ? Results.Ok() : Results.NotFound();
}).RequireAuthorization(Role("store"));

api.MapPost("/orders", async (OrderInput r, ClaimsPrincipal me, Db db) =>
{
    if (string.IsNullOrWhiteSpace(r.Address) || r.Items is not { Count: > 0 } || r.Items.Any(i => i.Quantity < 1))
        return Results.BadRequest("Add items and a delivery address");
    var ids = r.Items.Select(i => i.ProductId).ToList();
    var products = await db.Products.Where(p => ids.Contains(p.Id) && p.StoreId == r.StoreId).ToDictionaryAsync(p => p.Id);
    if (r.Items.Any(i => !products.ContainsKey(i.ProductId))) return Results.BadRequest("A product is no longer available");
    var order = new Order { CustomerId = Id(me), StoreId = r.StoreId, Address = r.Address };
    order.Items = r.Items.Select(i => new OrderItem { ProductId = i.ProductId, Name = products[i.ProductId].Name, UnitPrice = products[i.ProductId].Price, Quantity = i.Quantity }).ToList();
    order.Total = order.Items.Sum(i => i.UnitPrice * i.Quantity);
    db.Orders.Add(order);
    await db.SaveChangesAsync();
    return Results.Ok();
}).RequireAuthorization(Role("customer"));

api.MapGet("/orders", (ClaimsPrincipal me, Db db) =>
{
    var uid = Id(me);
    IQueryable<Order> q = db.Orders.Include(o => o.Items);
    if (me.IsInRole("customer")) q = q.Where(o => o.CustomerId == uid);
    else if (me.IsInRole("store")) q = q.Where(o => db.Stores.Any(s => s.Id == o.StoreId && s.OwnerId == uid));
    else if (me.IsInRole("rider")) q = q.Where(o => o.RiderId == uid || o.Status == "ready");
    return q.OrderByDescending(o => o.Id).ToListAsync();
}).RequireAuthorization();

api.MapPut("/orders/{id:int}/status", async (int id, StatusInput r, ClaimsPrincipal me, Db db) =>
{
    var uid = Id(me);
    var role = me.FindFirst("role")!.Value;
    var from = (role, r.Status) switch
    {
        ("store", "accepted" or "cancelled") => "placed",
        ("store", "ready") => "accepted",
        ("customer", "cancelled") => "placed",
        ("rider", "on_the_way") => "ready",
        ("rider", "delivered") => "on_the_way",
        _ => null
    };
    if (from is null) return Results.BadRequest("Status change not allowed");
    var q = db.Orders.Where(o => o.Id == id && o.Status == from);
    if (role == "customer") q = q.Where(o => o.CustomerId == uid);
    if (role == "store") q = q.Where(o => db.Stores.Any(s => s.Id == o.StoreId && s.OwnerId == uid));
    if (r.Status == "delivered") q = q.Where(o => o.RiderId == uid);
    var n = r.Status == "on_the_way"
        ? await q.ExecuteUpdateAsync(x => x.SetProperty(o => o.Status, r.Status).SetProperty(o => o.RiderId, uid))
        : await q.ExecuteUpdateAsync(x => x.SetProperty(o => o.Status, r.Status));
    return n == 1 ? Results.Ok() : Results.BadRequest("Order already changed. Refresh the page");
}).RequireAuthorization();

api.MapGet("/admin/users", (Db db) => db.Users.Select(u => new { u.Id, u.Name, u.Email, u.Role }).ToListAsync())
    .RequireAuthorization(Role("admin"));

app.Run("http://localhost:5000");

record Register(string Name, string Email, string Password, string Role);
record Login(string Email, string Password);
record ProductInput(string Name, decimal Price, string? Image);
record ItemInput(int ProductId, int Quantity);
record OrderInput(int StoreId, string Address, List<ItemInput> Items);
record StatusInput(string Status);

class User { public int Id { get; set; } public string Name { get; set; } = ""; public string Email { get; set; } = ""; public string PasswordHash { get; set; } = ""; public string Role { get; set; } = "customer"; }
class Store { public int Id { get; set; } public int OwnerId { get; set; } public string Name { get; set; } = ""; }
class Product { public int Id { get; set; } public int StoreId { get; set; } public string Name { get; set; } = ""; public decimal Price { get; set; } public string? Image { get; set; } }
class Order { public int Id { get; set; } public int CustomerId { get; set; } public int StoreId { get; set; } public int? RiderId { get; set; } public string Address { get; set; } = ""; public decimal Total { get; set; } public string Status { get; set; } = "placed"; public DateTime CreatedAt { get; set; } = DateTime.UtcNow; public List<OrderItem> Items { get; set; } = []; }
class OrderItem { public int Id { get; set; } public int OrderId { get; set; } public int ProductId { get; set; } public string Name { get; set; } = ""; public decimal UnitPrice { get; set; } public int Quantity { get; set; } }

class Db(DbContextOptions<Db> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<User>().ToTable("users").HasIndex(u => u.Email).IsUnique();
        m.Entity<Store>().ToTable("stores").HasOne<User>().WithMany().HasForeignKey(s => s.OwnerId);
        m.Entity<Product>().ToTable("products").HasOne<Store>().WithMany().HasForeignKey(p => p.StoreId);
        var o = m.Entity<Order>();
        o.ToTable("orders");
        o.HasOne<User>().WithMany().HasForeignKey(x => x.CustomerId);
        o.HasOne<User>().WithMany().HasForeignKey(x => x.RiderId);
        o.HasOne<Store>().WithMany().HasForeignKey(x => x.StoreId);
        m.Entity<OrderItem>().ToTable("order_items");
    }
}