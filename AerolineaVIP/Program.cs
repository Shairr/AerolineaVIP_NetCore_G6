//********************************************
// Punto de entrada ASP.NET Core 9.0 MVC (asíncrono) — Aerolínea VIP
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Roles;
using AerolineaVIP.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

//********************************************
// 1. Conexión SQL Server (Core_AerolineaVipIdentity — solo Identity)
//********************************************
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();
//********************************************

//********************************************
// 2. Conexión MongoDB (AerolineaVIP_MongoBD — entidades operacionales)
//********************************************
builder.Services.Configure<MongoDbSettings>(
    builder.Configuration.GetSection("MongoDbSettings"));
builder.Services.AddSingleton<AerolineaMongoContext>();
//********************************************

builder.Services.AddControllersWithViews();

//********************************************
// 3. Configuración de ASP.NET Core Identity + Roles
//********************************************
builder.Services.AddDefaultIdentity<IdentityUser>(options =>
{
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequiredLength = 3;

    options.SignIn.RequireConfirmedAccount = false;
    options.User.RequireUniqueEmail = false;
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<ApplicationDbContext>();

builder.Services.AddScoped<ServicioPermisos>();
//********************************************

//********************************************
// 4. Login Federado — Microsoft Entra ID (MOD-13, según LOGIN-FEDERADO-EJEMPLO)
//********************************************
var microsoftClientId = builder.Configuration["MicrosoftClientId"];
var microsoftSecretId = builder.Configuration["MicrosoftSecretId"];
if (!string.IsNullOrWhiteSpace(microsoftClientId) && !string.IsNullOrWhiteSpace(microsoftSecretId))
{
    builder.Services.AddAuthentication()
        .AddMicrosoftAccount(opciones =>
        {
            opciones.ClientId = microsoftClientId;
            opciones.ClientSecret = microsoftSecretId;
        });
}

builder.Services.PostConfigure<CookieAuthenticationOptions>(
    IdentityConstants.ApplicationScheme,
    opciones =>
    {
        opciones.LoginPath = "/Identity/Account/Login";
        opciones.AccessDeniedPath = "/Identity/Account/AccessDenied";
        opciones.ExpireTimeSpan = TimeSpan.FromMinutes(30);
        opciones.SlidingExpiration = true;
    });
//********************************************

//********************************************
// 5. Sesión temporal para el embudo de reserva de 4 pasos
//********************************************
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(20);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});
//********************************************

var app = builder.Build();

//********************************************
// 6. Verificación de conexiones existentes e inicialización de roles/usuarios (sin recrear BDs)
//********************************************
using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    var logger = services.GetRequiredService<ILogger<Program>>();
    try
    {
        var context = services.GetRequiredService<ApplicationDbContext>();
        if (await context.Database.CanConnectAsync())
        {
            logger.LogInformation("OK - Conectado a SQL Server (Core_AerolineaVipIdentity).");
            await RolesUsuarios.InitializeRoles(services);
        }
        else
        {
            logger.LogError("No se pudo establecer conexión con SQL Server (Core_AerolineaVipIdentity).");
        }

        var mongo = services.GetRequiredService<AerolineaMongoContext>();
        if (await mongo.ProbarConexionAsync())
        {
            logger.LogInformation("OK - Conectado a MongoDB (AerolineaVIP_MongoBD).");
        }
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Ocurrió un error al verificar conexiones o inicializar roles semilla.");
    }
}
//********************************************

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRouting();

app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapRazorPages()
   .WithStaticAssets();

await app.RunAsync();
//********************************************
