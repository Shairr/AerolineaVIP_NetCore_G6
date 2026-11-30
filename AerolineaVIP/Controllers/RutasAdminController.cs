//********************************************
// CRUD Completo de Rutas y Frecuencias en MongoDB
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Filters;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    [Authorize]
    public class RutasAdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<RutasAdminController> _logger;

        public RutasAdminController(AerolineaMongoContext context, ILogger<RutasAdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [AutorizarPermiso("Rutas", "Ver")]
        public async Task<IActionResult> Index()
        {
            try
            {
                var rutas = await _context.Rutas
                    .Find(Builders<Ruta>.Filter.Empty)
                    .SortBy(r => r.idSql)
                    .ToListAsync();
                return View(rutas);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar rutas.");
                TempData["Error"] = "No se pudo cargar el listado de rutas.";
                return View(new List<Ruta>());
            }
        }

        [AutorizarPermiso("Rutas", "Ver")]
        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var ruta = await _context.Rutas.Find(r => r._id == id).FirstOrDefaultAsync();
                if (ruta == null) return NotFound();
                return View(ruta);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar detalle de ruta {Id}.", id);
                TempData["Error"] = "No se pudo cargar el detalle de la ruta.";
                return RedirectToAction(nameof(Index));
            }
        }

        [AutorizarPermiso("Rutas", "Crear")]
        public async Task<IActionResult> Create()
        {
            try
            {
                var form = new Ruta { activa = true, tarifaReferencial = 450m };
                await CargarAeropuertosAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al abrir formulario de creación de ruta.");
                TempData["Error"] = "No se pudo abrir el formulario de ruta.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Rutas", "Crear")]
        public async Task<IActionResult> Create([Bind("origenAeropuertoId,destinoAeropuertoId,tarifaReferencial,activa,nuevaFrecuenciaDia,nuevaFrecuenciaSalida,nuevaFrecuenciaLlegada")] Ruta form)
        {
            try
            {
                if (form.origenAeropuertoId == form.destinoAeropuertoId)
                {
                    ModelState.AddModelError(nameof(Ruta.destinoAeropuertoId), "El aeropuerto de destino debe ser distinto al de origen.");
                }

                Aeropuerto? origen = null;
                Aeropuerto? destino = null;

                if (!string.IsNullOrEmpty(form.origenAeropuertoId) && ObjectId.TryParse(form.origenAeropuertoId, out _))
                    origen = await _context.Aeropuertos.Find(a => a._id == form.origenAeropuertoId).FirstOrDefaultAsync();

                if (!string.IsNullOrEmpty(form.destinoAeropuertoId) && ObjectId.TryParse(form.destinoAeropuertoId, out _))
                    destino = await _context.Aeropuertos.Find(a => a._id == form.destinoAeropuertoId).FirstOrDefaultAsync();

                if (origen == null) ModelState.AddModelError(nameof(Ruta.origenAeropuertoId), "Seleccione un origen válido.");
                if (destino == null) ModelState.AddModelError(nameof(Ruta.destinoAeropuertoId), "Seleccione un destino válido.");

                var frecuencias = new List<FrecuenciaRuta>();
                if (form.nuevaFrecuenciaDia.HasValue && !string.IsNullOrWhiteSpace(form.nuevaFrecuenciaSalida) && !string.IsNullOrWhiteSpace(form.nuevaFrecuenciaLlegada))
                {
                    if (!TimeSpan.TryParse(form.nuevaFrecuenciaSalida, out var hSal) || !TimeSpan.TryParse(form.nuevaFrecuenciaLlegada, out var hLleg) || hLleg <= hSal)
                    {
                        ModelState.AddModelError("", "La hora de llegada de la frecuencia debe ser posterior a la hora de salida.");
                    }
                    else
                    {
                        var todasRutas = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).ToListAsync();
                        int maxFrecId = todasRutas.SelectMany(r => r.frecuencias).Select(f => f.idSql).DefaultIfEmpty(0).Max();
                        frecuencias.Add(new FrecuenciaRuta
                        {
                            idSql = maxFrecId + 1,
                            diaSemana = form.nuevaFrecuenciaDia.Value,
                            horaSalida = hSal.ToString(@"hh\:mm\:ss"),
                            horaLlegada = hLleg.ToString(@"hh\:mm\:ss"),
                            activa = true
                        });
                    }
                }

                if (!ModelState.IsValid || origen == null || destino == null)
                {
                    await CargarAeropuertosAsync(form);
                    return View(form);
                }

                var ultima = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).SortByDescending(r => r.idSql).FirstOrDefaultAsync();

                var nueva = new Ruta
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = (ultima?.idSql ?? 0) + 1,
                    origen = origen.ComoResumen(),
                    destino = destino.ComoResumen(),
                    tarifaReferencial = form.tarifaReferencial,
                    activa = form.activa,
                    frecuencias = frecuencias
                };

                await _context.Rutas.InsertOneAsync(nueva);
                TempData["Exito"] = $"Ruta {nueva.RutaTexto} registrada correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al crear ruta.");
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "la ruta"));
                await CargarAeropuertosAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear ruta.");
                ModelState.AddModelError("", "Ocurrió un error inesperado al guardar la ruta.");
                await CargarAeropuertosAsync(form);
                return View(form);
            }
        }

        [AutorizarPermiso("Rutas", "Actualizar")]
        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var ruta = await _context.Rutas.Find(r => r._id == id).FirstOrDefaultAsync();
                if (ruta == null) return NotFound();

                ruta.origenAeropuertoId = ruta.origen.aeropuertoId;
                ruta.destinoAeropuertoId = ruta.destino.aeropuertoId;

                await CargarAeropuertosAsync(ruta);
                return View(ruta);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar ruta {Id} para edición.", id);
                TempData["Error"] = "No se pudo cargar la ruta seleccionada.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Rutas", "Actualizar")]
        public async Task<IActionResult> Edit(string id, [Bind("_id,origenAeropuertoId,destinoAeropuertoId,tarifaReferencial,activa,nuevaFrecuenciaDia,nuevaFrecuenciaSalida,nuevaFrecuenciaLlegada")] Ruta form)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _) || id != form._id)
                return NotFound();

            try
            {
                var original = await _context.Rutas.Find(r => r._id == id).FirstOrDefaultAsync();
                if (original == null) return NotFound();

                if (form.origenAeropuertoId == form.destinoAeropuertoId)
                {
                    ModelState.AddModelError(nameof(Ruta.destinoAeropuertoId), "El destino debe ser distinto al origen.");
                }

                var origen = !string.IsNullOrEmpty(form.origenAeropuertoId) && ObjectId.TryParse(form.origenAeropuertoId, out _)
                    ? await _context.Aeropuertos.Find(a => a._id == form.origenAeropuertoId).FirstOrDefaultAsync()
                    : null;
                var destino = !string.IsNullOrEmpty(form.destinoAeropuertoId) && ObjectId.TryParse(form.destinoAeropuertoId, out _)
                    ? await _context.Aeropuertos.Find(a => a._id == form.destinoAeropuertoId).FirstOrDefaultAsync()
                    : null;

                if (origen == null) ModelState.AddModelError(nameof(Ruta.origenAeropuertoId), "Seleccione un origen válido.");
                if (destino == null) ModelState.AddModelError(nameof(Ruta.destinoAeropuertoId), "Seleccione un destino válido.");

                if (form.nuevaFrecuenciaDia.HasValue && !string.IsNullOrWhiteSpace(form.nuevaFrecuenciaSalida) && !string.IsNullOrWhiteSpace(form.nuevaFrecuenciaLlegada))
                {
                    if (!TimeSpan.TryParse(form.nuevaFrecuenciaSalida, out var hSal) || !TimeSpan.TryParse(form.nuevaFrecuenciaLlegada, out var hLleg) || hLleg <= hSal)
                    {
                        ModelState.AddModelError("", "La hora de llegada debe ser posterior a la hora de salida.");
                    }
                    else
                    {
                        var todasRutas = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).ToListAsync();
                        int maxFrecId = todasRutas.SelectMany(r => r.frecuencias).Select(f => f.idSql).DefaultIfEmpty(0).Max();
                        original.frecuencias.Add(new FrecuenciaRuta
                        {
                            idSql = maxFrecId + 1,
                            diaSemana = form.nuevaFrecuenciaDia.Value,
                            horaSalida = hSal.ToString(@"hh\:mm\:ss"),
                            horaLlegada = hLleg.ToString(@"hh\:mm\:ss"),
                            activa = true
                        });
                    }
                }

                if (!ModelState.IsValid || origen == null || destino == null)
                {
                    form.frecuencias = original.frecuencias;
                    await CargarAeropuertosAsync(form);
                    return View(form);
                }

                original.origen = origen.ComoResumen();
                original.destino = destino.ComoResumen();
                original.tarifaReferencial = form.tarifaReferencial;
                original.activa = form.activa;

                await _context.Rutas.ReplaceOneAsync(r => r._id == id, original);
                TempData["Exito"] = $"Ruta {original.RutaTexto} actualizada correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al actualizar ruta {Id}.", id);
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "la ruta"));
                await CargarAeropuertosAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al actualizar ruta {Id}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar la ruta.");
                await CargarAeropuertosAsync(form);
                return View(form);
            }
        }

        [AutorizarPermiso("Rutas", "Eliminar")]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var ruta = await _context.Rutas.Find(r => r._id == id).FirstOrDefaultAsync();
                if (ruta == null) return NotFound();
                return View(ruta);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar ruta {Id} para eliminación.", id);
                TempData["Error"] = "No se pudo cargar la ruta seleccionada.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Rutas", "Eliminar")]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var ruta = await _context.Rutas.Find(r => r._id == id).FirstOrDefaultAsync();
                if (ruta == null) return NotFound();

                var tieneVuelos = await _context.Vuelos.Find(v => v.ruta.rutaId == id).AnyAsync();
                if (tieneVuelos)
                {
                    ModelState.AddModelError("", "No se puede eliminar: existen vuelos programados asociados a esta ruta.");
                    return View("Delete", ruta);
                }

                await _context.Rutas.DeleteOneAsync(r => r._id == id);
                TempData["Exito"] = $"Ruta {ruta.RutaTexto} eliminada correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar ruta {Id}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar la ruta.";
                return RedirectToAction(nameof(Index));
            }
        }

        private async Task CargarAeropuertosAsync(Ruta form)
        {
            var aeropuertos = await _context.Aeropuertos.Find(Builders<Aeropuerto>.Filter.Empty).SortBy(a => a.localidad).ToListAsync();
            var items = aeropuertos.Select(a => new { Id = a._id, Texto = a.EtiquetaCompleta }).ToList();
            ViewData["Origenes"] = new SelectList(items, "Id", "Texto", form.origenAeropuertoId);
            ViewData["Destinos"] = new SelectList(items, "Id", "Texto", form.destinoAeropuertoId);
        }
    }
}
//********************************************
