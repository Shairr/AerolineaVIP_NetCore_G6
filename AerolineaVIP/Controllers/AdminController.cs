//********************************************
// Pantalla 17 (MOD-12 Dashboard Operacional) y Pantalla 21 (Consultas y Reportes)
// (100% asíncrono, indicadores reales desde MongoDB y SQL Identity, sin ViewModels)
//********************************************
using System.Text;
using AerolineaVIP.Data;
using AerolineaVIP.Filters;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    [Authorize]
    public class AdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly ILogger<AdminController> _logger;

        public AdminController(
            AerolineaMongoContext context,
            UserManager<IdentityUser> userManager,
            RoleManager<IdentityRole> roleManager,
            ILogger<AdminController> logger)
        {
            _context = context;
            _userManager = userManager;
            _roleManager = roleManager;
            _logger = logger;
        }

        // Pantalla 17 — MOD-12 Dashboard Operacional
        [AutorizarPermiso("Dashboard", "Ver")]
        public async Task<IActionResult> Index()
        {
            try
            {
                var vuelos = await _context.Vuelos.Find(Builders<Vuelo>.Filter.Empty).ToListAsync();
                var aeronaves = await _context.Aeronaves.Find(Builders<Aeronave>.Filter.Empty).SortBy(a => a.matricula).ToListAsync();
                var reservas = await _context.Reservas.Find(Builders<Reserva>.Filter.Empty).ToListAsync();
                var compras = await _context.Compras.Find(Builders<Compra>.Filter.Empty).SortByDescending(c => c.fechaCompra).ToListAsync();
                var asignacionesOcupadas = await _context.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.Empty);
                var totalPasajeros = await _context.Pasajeros.CountDocumentsAsync(Builders<Pasajero>.Filter.Empty);
                var totalUsuarios = await _userManager.Users.CountAsync();
                var totalRoles = await _roleManager.Roles.CountAsync();

                Vuelo.CalcularOcupacion(vuelos, asignacionesOcupadas);

                var vuelosConAeronave = vuelos.Where(v => v.aeronave != null && v.estado != "CANCELADO").ToList();
                int capacidadTotal = vuelosConAeronave.Sum(v => v.aeronave!.capacidadAsientos);
                int ocupadosTotal = vuelosConAeronave.Sum(v => v.AsientosOcupados);
                double tasaOcupacion = capacidadTotal > 0 ? Math.Round((double)ocupadosTotal / capacidadTotal * 100.0, 1) : 0;

                var vuelosPorAeronave = vuelos
                    .Where(v => v.aeronave != null)
                    .GroupBy(v => v.aeronave!.aeronaveId)
                    .ToDictionary(g => g.Key, g => g.Count());
                foreach (var aero in aeronaves)
                {
                    aero.TotalVuelosAsignados = vuelosPorAeronave.GetValueOrDefault(aero._id, 0);
                }

                ViewBag.TotalVuelos = vuelos.Count;
                ViewBag.VuelosActivos = vuelos.Count(v => v.estado == "PROGRAMADO" || v.estado == "CONFIRMADO");
                ViewBag.TasaOcupacion = tasaOcupacion;
                ViewBag.AsientosOcupadosTotal = ocupadosTotal;
                ViewBag.CapacidadTotal = capacidadTotal;
                ViewBag.ReservasActivas = reservas.Count(r => r.estado == "CONFIRMADA" || r.estado == "PENDIENTE");
                ViewBag.ReservasConfirmadas = reservas.Count(r => r.estado == "CONFIRMADA");
                ViewBag.ReservasPendientes = reservas.Count(r => r.estado == "PENDIENTE");
                ViewBag.ComprasPagadas = compras.Count(c => c.estado == "PAGADA");
                ViewBag.IngresosSimulados = compras.Where(c => c.estado == "PAGADA").Sum(c => c.importe);
                ViewBag.ComprasRecientes = compras.Take(5).ToList();
                ViewBag.TotalPasajeros = totalPasajeros;
                ViewBag.TotalUsuarios = totalUsuarios;
                ViewBag.TotalRoles = totalRoles;
                ViewBag.Aeronaves = aeronaves;

                var vuelosRecientes = vuelos.OrderByDescending(v => v.fechaOperacion).Take(6).ToList();
                return View(vuelosRecientes);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar el Dashboard operacional (MOD-12).");
                TempData["Error"] = "No se pudieron calcular los indicadores del dashboard.";
                return View(new List<Vuelo>());
            }
        }

        // Pantalla 21 — Consultas y Reportes Administrativos (RF-045 / RF-046)
        [AutorizarPermiso("Reportes", "Ver")]
        public async Task<IActionResult> Reportes(
            string tipoReporte = "ocupacion",
            DateTime? fechaDesde = null,
            DateTime? fechaHasta = null,
            string? rutaIata = null)
        {
            try
            {
                ViewBag.TipoReporte = tipoReporte;
                ViewBag.FechaDesde = fechaDesde?.ToString("yyyy-MM-dd");
                ViewBag.FechaHasta = fechaHasta?.ToString("yyyy-MM-dd");
                ViewBag.RutaIata = rutaIata;

                var rutas = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).SortBy(r => r.idSql).ToListAsync();
                ViewBag.RutasDisponibles = rutas;

                var vuelos = await _context.Vuelos.Find(Builders<Vuelo>.Filter.Empty).SortByDescending(v => v.fechaOperacion).ToListAsync();
                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.Empty);
                Vuelo.CalcularOcupacion(vuelos, asignaciones);

                if (fechaDesde.HasValue)
                    vuelos = vuelos.Where(v => v.fechaOperacion.Date >= fechaDesde.Value.Date).ToList();
                if (fechaHasta.HasValue)
                    vuelos = vuelos.Where(v => v.fechaOperacion.Date <= fechaHasta.Value.Date).ToList();
                if (!string.IsNullOrWhiteSpace(rutaIata))
                    vuelos = vuelos.Where(v => v.ruta.destino.codigoIATA == rutaIata || v.ruta.origen.codigoIATA == rutaIata).ToList();

                var compras = await _context.Compras.Find(Builders<Compra>.Filter.Empty).SortByDescending(c => c.fechaCompra).ToListAsync();
                if (fechaDesde.HasValue)
                    compras = compras.Where(c => c.fechaCompra.Date >= fechaDesde.Value.Date).ToList();
                if (fechaHasta.HasValue)
                    compras = compras.Where(c => c.fechaCompra.Date <= fechaHasta.Value.Date).ToList();

                var reservas = await _context.Reservas.Find(Builders<Reserva>.Filter.Empty).SortByDescending(r => r.fechaCreacion).ToListAsync();
                if (fechaDesde.HasValue)
                    reservas = reservas.Where(r => r.fechaCreacion.Date >= fechaDesde.Value.Date).ToList();
                if (fechaHasta.HasValue)
                    reservas = reservas.Where(r => r.fechaCreacion.Date <= fechaHasta.Value.Date).ToList();

                ViewBag.ComprasReporte = compras;
                ViewBag.ReservasReporte = reservas;
                return View(vuelos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al generar reportes administrativos.");
                TempData["Error"] = "No se pudo generar el reporte solicitado.";
                return View(new List<Vuelo>());
            }
        }

        [AutorizarPermiso("Reportes", "Ver")]
        public async Task<IActionResult> ExportarOcupacionCsv()
        {
            try
            {
                var vuelos = await _context.Vuelos.Find(Builders<Vuelo>.Filter.Empty).SortByDescending(v => v.fechaOperacion).ToListAsync();
                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.Empty);
                Vuelo.CalcularOcupacion(vuelos, asignaciones);

                var sb = new StringBuilder();
                sb.AppendLine("Codigo,Ruta,Fecha,Horario,Aeronave,Ocupados,Capacidad,PorcentajeOcupacion,Estado");
                foreach (var v in vuelos)
                {
                    sb.AppendLine($"{v.CodigoVuelo},{v.ruta.origen.codigoIATA}-{v.ruta.destino.codigoIATA},{v.FechaTexto},{v.HorarioTexto},{v.aeronave?.matricula ?? "N/A"},{v.AsientosOcupados},{v.Capacidad ?? 0},{v.PorcentajeOcupacion}%,{v.estado}");
                }

                return File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"Reporte_Ocupacion_AerolineaVIP_{DateTime.Now:yyyyMMdd}.csv");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al exportar CSV de ocupación.");
                TempData["Error"] = "No se pudo exportar el reporte CSV.";
                return RedirectToAction(nameof(Reportes));
            }
        }
    }
}
//********************************************
