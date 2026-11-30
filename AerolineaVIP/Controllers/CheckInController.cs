//********************************************
// Pantallas 15 y 16: Check-in en Línea y Pase de Abordar VIP (MongoDB)
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    [Authorize]
    public class CheckInController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<CheckInController> _logger;

        public CheckInController(
            AerolineaMongoContext context,
            UserManager<IdentityUser> userManager,
            ILogger<CheckInController> logger)
        {
            _context = context;
            _userManager = userManager;
            _logger = logger;
        }

        // Pantalla 15: Check-in en línea
        [HttpGet]
        public async Task<IActionResult> Index(string? codigoReserva)
        {
            try
            {
                var usuario = await _userManager.GetUserAsync(User);
                if (usuario == null) return Challenge();

                bool esCounterOAdmin = User.IsInRole("Superusuario") || User.IsInRole("Administrador") || User.IsInRole("Counter");
                Reserva? reserva = null;

                if (!string.IsNullOrWhiteSpace(codigoReserva))
                {
                    string codLimpio = codigoReserva.Trim().ToUpperInvariant();
                    reserva = await _context.Reservas
                        .Find(r => r.codigoReserva == codLimpio)
                        .FirstOrDefaultAsync();

                    if (reserva == null)
                    {
                        TempData["Error"] = $"No se encontró ninguna reserva con el código '{codLimpio}'.";
                    }
                    else if (!esCounterOAdmin && !string.Equals(reserva.usuarioId, usuario.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        // CP-021: denegar check-in sobre reserva ajena
                        TempData["Error"] = "No está autorizado para realizar check-in en una reserva que pertenece a otro titular.";
                        reserva = null;
                    }
                }
                else
                {
                    var filtro = esCounterOAdmin
                        ? Builders<Reserva>.Filter.Eq(r => r.estado, "CONFIRMADA")
                        : Builders<Reserva>.Filter.Eq(r => r.usuarioId, usuario.Id) & Builders<Reserva>.Filter.Eq(r => r.estado, "CONFIRMADA");

                    reserva = await _context.Reservas
                        .Find(filtro)
                        .SortByDescending(r => r.fechaCreacion)
                        .FirstOrDefaultAsync();
                }

                if (reserva != null)
                {
                    await CargarDetallesCheckInAsync(reserva);
                }

                ViewBag.CodigoBuscado = codigoReserva;
                ViewBag.EsCounterOAdmin = esCounterOAdmin;
                return View(reserva);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar el módulo de check-in.");
                TempData["Error"] = "No se pudo consultar la información de check-in.";
                return View((Reserva?)null);
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Procesar(string reservaId, string[]? asignacionesSeleccionadas, bool declaraSeguridad)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return RedirectToAction(nameof(Index));

            try
            {
                var usuario = await _userManager.GetUserAsync(User);
                if (usuario == null) return Challenge();

                var reserva = await _context.Reservas.Find(r => r._id == reservaId).FirstOrDefaultAsync();
                if (reserva == null) return NotFound();

                bool esCounterOAdmin = User.IsInRole("Superusuario") || User.IsInRole("Administrador") || User.IsInRole("Counter");
                if (!esCounterOAdmin && !string.Equals(reserva.usuarioId, usuario.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return Forbid();
                }

                if (!declaraSeguridad)
                {
                    TempData["Error"] = "Debe aceptar la declaración de seguridad y equipaje antes de confirmar el check-in.";
                    return RedirectToAction(nameof(Index), new { codigoReserva = reserva.codigoReserva });
                }

                if (asignacionesSeleccionadas == null || asignacionesSeleccionadas.Length == 0)
                {
                    TempData["Error"] = "Seleccione al menos un pasajero elegible para completar el check-in.";
                    return RedirectToAction(nameof(Index), new { codigoReserva = reserva.codigoReserva });
                }

                await CargarDetallesCheckInAsync(reserva);

                var todasAsignacionesConCheckIn = await _context.Asignaciones
                    .Find(a => a.checkIn != null)
                    .ToListAsync();
                int nextCheckInSql = todasAsignacionesConCheckIn
                    .Select(a => a.checkIn!.idSql)
                    .DefaultIfEmpty(0)
                    .Max() + 1;

                int completados = 0;
                foreach (var asigId in asignacionesSeleccionadas.Distinct())
                {
                    var asig = reserva.Asignaciones.FirstOrDefault(a => a._id == asigId);
                    if (asig == null) continue;

                    var eval = asig.EvaluarElegibilidadCheckIn(reserva, reserva.CompraAsociada, esCounterOAdmin);
                    if (!eval.Elegible)
                    {
                        TempData["Error"] = eval.Motivo;
                        continue;
                    }

                    var checkInDoc = new CheckInEmb
                    {
                        idSql = nextCheckInSql++,
                        fechaRegistro = DateTime.UtcNow,
                        estado = "COMPLETADO"
                    };

                    await _context.Asignaciones.UpdateOneAsync(
                        a => a._id == asig._id,
                        Builders<Asignacion>.Update.Set(a => a.checkIn, checkInDoc));
                    completados++;
                }

                if (completados > 0)
                {
                    TempData["Exito"] = $"Check-in completado para {completados} pasajero(s). Ya puedes visualizar e imprimir el Pase de Abordar VIP.";
                    return RedirectToAction(nameof(PaseAbordar), new { reservaId = reserva._id });
                }

                return RedirectToAction(nameof(Index), new { codigoReserva = reserva.codigoReserva });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al procesar check-in de reserva {ReservaId}.", reservaId);
                TempData["Error"] = "Ocurrió un error inesperado al registrar el check-in.";
                return RedirectToAction(nameof(Index));
            }
        }

        // Pantalla 16 (Variante Boarding Pass): Pase de Abordar VIP con QR SVG
        [HttpGet]
        public async Task<IActionResult> PaseAbordar(string reservaId)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var usuario = await _userManager.GetUserAsync(User);
                if (usuario == null) return Challenge();

                var reserva = await _context.Reservas.Find(r => r._id == reservaId).FirstOrDefaultAsync();
                if (reserva == null) return NotFound();

                bool esCounterOAdmin = User.IsInRole("Superusuario") || User.IsInRole("Administrador") || User.IsInRole("Counter");
                if (!esCounterOAdmin && !string.Equals(reserva.usuarioId, usuario.Id, StringComparison.OrdinalIgnoreCase))
                {
                    return Forbid();
                }

                await CargarDetallesCheckInAsync(reserva);
                return View(reserva);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar pase de abordar para reserva {ReservaId}.", reservaId);
                TempData["Error"] = "No se pudo cargar el pase de abordar.";
                return RedirectToAction(nameof(Index));
            }
        }

        private async Task CargarDetallesCheckInAsync(Reserva reserva)
        {
            reserva.Asignaciones = await _context.Asignaciones
                .Find(a => a.reservaId == reserva._id)
                .SortBy(a => a.numeroAsiento)
                .ToListAsync();

            reserva.CompraAsociada = await _context.Compras
                .Find(c => c.reservaId == reserva._id)
                .SortByDescending(c => c.fechaCompra)
                .FirstOrDefaultAsync();

            var vueloIds = reserva.Asignaciones.Select(a => a.vueloId).Distinct().ToList();
            var pasajeroIds = reserva.Asignaciones.Select(a => a.pasajeroId).Distinct().ToList();

            var vuelos = vueloIds.Count > 0 ? await _context.Vuelos.Find(v => vueloIds.Contains(v._id)).ToListAsync() : new List<Vuelo>();
            var pasajeros = pasajeroIds.Count > 0 ? await _context.Pasajeros.Find(p => pasajeroIds.Contains(p._id)).ToListAsync() : new List<Pasajero>();

            var mapVuelos = vuelos.ToDictionary(v => v._id);
            var mapPasajeros = pasajeros.ToDictionary(p => p._id);

            foreach (var a in reserva.Asignaciones)
            {
                if (mapVuelos.TryGetValue(a.vueloId, out var v)) a.VueloDetalle = v;
                if (mapPasajeros.TryGetValue(a.pasajeroId, out var p)) a.PasajeroDetalle = p;
            }

            reserva.VueloPrincipal = reserva.Asignaciones.FirstOrDefault()?.VueloDetalle;

            if (reserva.VueloPrincipal != null)
            {
                var todasAsigVuelo = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, reserva.VueloPrincipal._id));
                Aeronave? aero = reserva.VueloPrincipal.aeronave != null
                    ? await _context.Aeronaves.Find(a => a._id == reserva.VueloPrincipal.aeronave.aeronaveId).FirstOrDefaultAsync()
                    : null;
                reserva.VueloPrincipal.CalcularAsientos(aero, todasAsigVuelo);
            }
        }
    }
}
//********************************************
