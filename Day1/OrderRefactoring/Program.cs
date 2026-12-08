using OrderRefactoring.Controllers;
using OrderRefactoring.Repositories;
using OrderRefactoring.Services;
using OrderRefactoring.Data;
using OrderRefactoring.Models;
using Microsoft.EntityFrameworkCore;
using OrderRefactoring.Services.Discounts;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();


builder.Services.AddDbContext<ShopContext>(options =>
    options.UseSqlite("Data Source=shop.db"));

builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddScoped<IOrderService, OrderService>();
builder.Services.AddScoped<IDiscountStrategy, CustomerTierDiscountStrategy>();
builder.Services.AddScoped<IDiscountStrategy, OrderValueDiscountStrategy>();
builder.Services.AddScoped<IDiscountStrategy, CategoryDiscountStrategy>();
builder.Services.AddScoped<IDiscountStrategy, CouponDiscountStrategy>();


var app = builder.Build();

// Create database and sample data
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ShopContext>();

    db.Database.EnsureCreated();

    if (!db.Customers.Any())
    {
        db.Customers.Add(new Customer
        {
            Id = 1,
            Name = "Test Customer",
            Email = "test@gmail.com",
            Tier = "GOLD",
            IsBlocked = false,
            CreditLimit = 10000,
            OutstandingBalance = 0
        });

        db.Products.Add(new Product
        {
            Id = 1,
            Name = "Laptop",
            Category = "Electronics",
            Price = 500,
            Stock = 20,
            IsActive = true
        });

        db.SaveChanges();
    }
}

app.MapControllers();

app.Run();

public partial class Program { }