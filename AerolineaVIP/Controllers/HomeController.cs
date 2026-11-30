//********************************************
// Controlador Principal — Pantalla 1 (Home/Index), About, Contact y VerRoles
//********************************************
using System.Diagnostics;
using AerolineaVIP.Data;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    public class HomeController : Controller
    {
        private readonly AerolineaMongoContext _mongo;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<HomeController> _logger;

        public HomeController(
            AerolineaMongoContext mongo,
            UserManager<IdentityUser> userManager,
            ILogger<HomeController> logger)
        {
            _mongo = mongo;
            _userManager = userManager;
            _logger = logger;
        }

        // Pantalla 1: Página de inicio de la aerolínea
        public async Task<IActionResult> Index()
        {
            try
            {
                var aeropuertos = await _mongo.Aeropuertos
                    .Find(a => a.activo)
                    .SortBy(a => a.localidad)
                    .ToListAsync();

                var rutas = await _mongo.Rutas
                    .Find(r => r.activa)
                    .SortBy(r => r.idSql)
                    .ToListAsync();

                var rutasDesdeQuito = rutas
                    .Where(r => r.origen.codigoIATA == "UIO" || r.destino.codigoIATA == "GPS")
                    .GroupBy(r => r.destino.codigoIATA)
                    .Select(g => g.First())
                    .ToList();

                var primeraAeronave = await _mongo.Aeronaves
                    .Find(Builders<Aeronave>.Filter.Empty)
                    .FirstOrDefaultAsync();

                var proximoVuelo = await _mongo.Vuelos
                    .Find(v => v.estado != "CANCELADO" && v.fechaOperacion >= DateTime.UtcNow.Date)
                    .SortBy(v => v.fechaOperacion)
                    .FirstOrDefaultAsync();

                if (proximoVuelo == null)
                {
                    proximoVuelo = await _mongo.Vuelos
                        .Find(v => v.estado != "CANCELADO")
                        .SortByDescending(v => v.fechaOperacion)
                        .FirstOrDefaultAsync();
                }

                ViewBag.Aeropuertos = aeropuertos;
                ViewBag.AeronaveInsignia = primeraAeronave;
                ViewBag.FechaSugerida = (proximoVuelo?.fechaOperacion ?? DateTime.Today.AddDays(1)).ToString("yyyy-MM-dd");

                return View(rutasDesdeQuito);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar la portada principal desde MongoDB.");
                TempData["Error"] = "No se pudieron cargar los destinos disponibles en este momento.";
                ViewBag.Aeropuertos = new List<Aeropuerto>();
                ViewBag.FechaSugerida = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
                return View(new List<Ruta>());
            }
        }

        public IActionResult About()
        {
            return View();
        }

        public IActionResult Contact()
        {
            return View();
        }

        // Conocer el rol actual del usuario autenticado (según 02_guia_gestion_roles)
        public async Task<IActionResult> VerRoles()
        {
            if (User.Identity?.IsAuthenticated != true)
            {
                return RedirectToAction(nameof(Index));
            }

            try
            {
                var user = await _userManager.GetUserAsync(User);
                if (user == null)
                {
                    ViewBag.Roles = new List<string>();
                    return View();
                }

                var roles = await _userManager.GetRolesAsync(user);
                ViewBag.Roles = roles;
                ViewBag.NombreUsuario = user.UserName;
                ViewBag.CorreoUsuario = user.Email;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al consultar los roles del usuario actual.");
                TempData["Error"] = "No se pudo consultar la información de tu rol en este momento.";
                ViewBag.Roles = new List<string>();
            }

            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            ViewData["RequestId"] = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
            return View();
        }
    }
}
//********************************************
