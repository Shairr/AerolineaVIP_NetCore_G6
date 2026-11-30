//********************************************
// Pantallas 5, 6 y 7: Búsqueda de Vuelos, Resultados y Disponibilidad de Asientos
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    public class VuelosController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<VuelosController> _logger;

        public VuelosController(AerolineaMongoContext context, ILogger<VuelosController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // Pantalla 5: Búsqueda de vuelos
        [HttpGet]
        public async Task<IActionResult> Buscar()
        {
            try
            {
                var aeropuertos = await _context.Aeropuertos
                    .Find(a => a.activo)
                    .SortBy(a => a.localidad)
                    .ToListAsync();

                var rutas = await _context.Rutas
                    .Find(r => r.activa)
                    .SortBy(r => r.idSql)
                    .ToListAsync();

                var proximoVuelo = await _context.Vuelos
                    .Find(v => v.estado != "CANCELADO" && v.fechaOperacion >= DateTime.UtcNow.Date)
                    .SortBy(v => v.fechaOperacion)
                    .FirstOrDefaultAsync();

                if (proximoVuelo == null)
                {
                    proximoVuelo = await _context.Vuelos
                        .Find(v => v.estado != "CANCELADO")
                        .SortByDescending(v => v.fechaOperacion)
                        .FirstOrDefaultAsync();
                }

                ViewBag.Aeropuertos = aeropuertos;
                ViewBag.FechaSugerida = (proximoVuelo?.fechaOperacion ?? DateTime.Today.AddDays(1)).ToString("yyyy-MM-dd");
                return View(rutas);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar la búsqueda de vuelos.");
                TempData["Error"] = "No se pudo cargar el buscador de vuelos.";
                ViewBag.Aeropuertos = new List<Aeropuerto>();
                ViewBag.FechaSugerida = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
                return View(new List<Ruta>());
            }
        }

        // Pantalla 6: Resultados y horarios
        [HttpGet]
        public async Task<IActionResult> Resultados(
            string origen = "UIO",
            string destino = "GYE",
            DateTime? fechaSalida = null,
            int pasajeros = 1)
        {
            try
            {
                origen = string.IsNullOrWhiteSpace(origen) ? "UIO" : origen.Trim().ToUpperInvariant();
                destino = string.IsNullOrWhiteSpace(destino) ? "GYE" : destino.Trim().ToUpperInvariant();
                pasajeros = Math.Clamp(pasajeros, 1, 7);

                var aeropuertos = await _context.Aeropuertos.Find(a => a.activo).SortBy(a => a.localidad).ToListAsync();
                ViewBag.Aeropuertos = aeropuertos;
                ViewBag.Origen = origen;
                ViewBag.Destino = destino;
                ViewBag.FechaSalida = fechaSalida?.ToString("yyyy-MM-dd");
                ViewBag.Pasajeros = pasajeros;

                // Soporte para búsqueda de itinerario dominical Quito <-> Galápagos (escala en GYE)
                bool esGalapagosConEscala = (origen == "UIO" && destino == "GPS") || (origen == "GPS" && destino == "UIO");
                ViewBag.EsGalapagosConEscala = esGalapagosConEscala;

                List<Vuelo> vuelos;
                if (esGalapagosConEscala)
                {
                    var filtroDom = Builders<Vuelo>.Filter.Eq(v => v.frecuencia.diaSemana, 7)
                                  & Builders<Vuelo>.Filter.Ne(v => v.estado, "CANCELADO");
                    if (fechaSalida.HasValue)
                    {
                        var fechaUtc = DateTime.SpecifyKind(fechaSalida.Value.Date, DateTimeKind.Utc);
                        vuelos = await _context.Vuelos
                            .Find(filtroDom & Builders<Vuelo>.Filter.Eq(v => v.fechaOperacion, fechaUtc))
                            .SortBy(v => v.frecuencia.horaSalida)
                            .ToListAsync();

                        if (vuelos.Count == 0)
                        {
                            ViewBag.MensajeInformativo = "La ruta a Galápagos opera únicamente los domingos (4 tramos con escala en Guayaquil). A continuación se muestran los vuelos dominicales programados más cercanos.";
                            vuelos = await _context.Vuelos
                                .Find(filtroDom)
                                .SortByDescending(v => v.fechaOperacion)
                                .ThenBy(v => v.frecuencia.horaSalida)
                                .Limit(8)
                                .ToListAsync();
                        }
                    }
                    else
                    {
                        vuelos = await _context.Vuelos
                            .Find(filtroDom)
                            .SortByDescending(v => v.fechaOperacion)
                            .ThenBy(v => v.frecuencia.horaSalida)
                            .Limit(8)
                            .ToListAsync();
                    }
                }
                else
                {
                    var filtroRuta = Builders<Vuelo>.Filter.Eq(v => v.ruta.origen.codigoIATA, origen)
                                   & Builders<Vuelo>.Filter.Eq(v => v.ruta.destino.codigoIATA, destino)
                                   & Builders<Vuelo>.Filter.Ne(v => v.estado, "CANCELADO");

                    if (fechaSalida.HasValue)
                    {
                        var fechaUtc = DateTime.SpecifyKind(fechaSalida.Value.Date, DateTimeKind.Utc);
                        vuelos = await _context.Vuelos
                            .Find(filtroRuta & Builders<Vuelo>.Filter.Eq(v => v.fechaOperacion, fechaUtc))
                            .SortBy(v => v.frecuencia.horaSalida)
                            .ToListAsync();

                        if (vuelos.Count == 0)
                        {
                            ViewBag.MensajeInformativo = "No existen vuelos programados para esa fecha exacta (verifique los días de operación autorizados de la ruta). Mostrando operaciones programadas más cercanas:";
                            vuelos = await _context.Vuelos
                                .Find(filtroRuta)
                                .SortByDescending(v => v.fechaOperacion)
                                .ThenBy(v => v.frecuencia.horaSalida)
                                .Limit(9)
                                .ToListAsync();
                        }
                    }
                    else
                    {
                        vuelos = await _context.Vuelos
                            .Find(filtroRuta)
                            .SortByDescending(v => v.fechaOperacion)
                            .ThenBy(v => v.frecuencia.horaSalida)
                            .Limit(9)
                            .ToListAsync();
                    }
                }

                var vueloIds = vuelos.Select(v => v._id).ToList();
                var asignaciones = vueloIds.Count > 0
                    ? await _context.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.In(a => a.vueloId, vueloIds))
                    : new List<Asignacion>();

                Vuelo.CalcularOcupacion(vuelos, asignaciones);
                return View(vuelos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al buscar vuelos en MongoDB.");
                TempData["Error"] = "No se pudieron consultar los vuelos en este momento.";
                ViewBag.Aeropuertos = new List<Aeropuerto>();
                return View(new List<Vuelo>());
            }
        }

        // Pantalla 7: Consulta pública de disponibilidad de asientos (Phenom 300E)
        [HttpGet]
        public async Task<IActionResult> Disponibilidad(string id, int pasajeros = 1)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == id).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();

                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, id));

                Aeronave? aeronave = null;
                if (vuelo.aeronave != null)
                {
                    aeronave = await _context.Aeronaves
                        .Find(a => a._id == vuelo.aeronave.aeronaveId)
                        .FirstOrDefaultAsync();
                }

                vuelo.CalcularAsientos(aeronave, asignaciones);
                ViewBag.Pasajeros = Math.Clamp(pasajeros, 1, 7);
                return View(vuelo);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al consultar disponibilidad del vuelo {VueloId}.", id);
                TempData["Error"] = "No se pudo consultar la disponibilidad del vuelo.";
                return RedirectToAction(nameof(Buscar));
            }
        }
    }
}
//********************************************
