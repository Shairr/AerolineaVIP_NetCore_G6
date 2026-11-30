//********************************************
// CRUD Completo de Itinerarios y Tramos en MongoDB (RF-042 / RF-052)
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
    public class ItinerariosAdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<ItinerariosAdminController> _logger;

        public ItinerariosAdminController(AerolineaMongoContext context, ILogger<ItinerariosAdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [AutorizarPermiso("Itinerarios", "Ver")]
        public async Task<IActionResult> Index()
        {
            try
            {
                var itinerarios = await _context.Itinerarios
                    .Find(Builders<Itinerario>.Filter.Empty)
                    .SortByDescending(i => i.idSql)
                    .ToListAsync();
                return View(itinerarios);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar itinerarios.");
                TempData["Error"] = "No se pudo cargar el listado de itinerarios.";
                return View(new List<Itinerario>());
            }
        }

        [AutorizarPermiso("Itinerarios", "Ver")]
        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var itinerario = await _context.Itinerarios.Find(i => i._id == id).FirstOrDefaultAsync();
                if (itinerario == null) return NotFound();

                var vueloIds = itinerario.tramos.OrderBy(t => t.orden).Select(t => t.vueloId).ToList();
                if (vueloIds.Count > 0)
                {
                    var vuelos = await _context.Vuelos.Find(v => vueloIds.Contains(v._id)).ToListAsync();
                    var mapa = vuelos.ToDictionary(v => v._id);
                    itinerario.VuelosDetallados = vueloIds.Where(vid => mapa.ContainsKey(vid)).Select(vid => mapa[vid]).ToList();
                }

                return View(itinerario);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al ver detalle de itinerario {Id}.", id);
                TempData["Error"] = "No se pudo cargar el detalle del itinerario.";
                return RedirectToAction(nameof(Index));
            }
        }

        [AutorizarPermiso("Itinerarios", "Crear")]
        public async Task<IActionResult> Create()
        {
            try
            {
                var form = new Itinerario { estado = "ACTIVO" };
                await CargarListasAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al abrir formulario de nuevo itinerario.");
                TempData["Error"] = "No se pudo abrir el formulario de itinerario.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Itinerarios", "Crear")]
        public async Task<IActionResult> Create([Bind("referencia,nombre,estado,vuelosSeleccionados")] Itinerario form)
        {
            try
            {
                form.referencia = (form.referencia ?? string.Empty).Trim().ToUpperInvariant();
                var existeRef = await _context.Itinerarios.Find(i => i.referencia == form.referencia).AnyAsync();
                if (existeRef)
                    ModelState.AddModelError(nameof(Itinerario.referencia), "Ya existe un itinerario con esa referencia.");

                var vuelosValidos = await ValidarYObtenerVuelosTramosAsync(form.vuelosSeleccionados);

                if (!ModelState.IsValid)
                {
                    await CargarListasAsync(form);
                    return View(form);
                }

                var ultimoIt = await _context.Itinerarios.Find(Builders<Itinerario>.Filter.Empty).SortByDescending(i => i.idSql).FirstOrDefaultAsync();
                var todosIt = await _context.Itinerarios.Find(Builders<Itinerario>.Filter.Empty).ToListAsync();
                int maxTramoId = todosIt.SelectMany(i => i.tramos).Select(t => t.idSql).DefaultIfEmpty(0).Max();

                var tramos = vuelosValidos.Select((v, idx) => new TramoItinerario
                {
                    idSql = maxTramoId + idx + 1,
                    orden = idx + 1,
                    vueloId = v._id
                }).ToList();

                var nuevo = new Itinerario
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = (ultimoIt?.idSql ?? 0) + 1,
                    referencia = form.referencia,
                    nombre = form.nombre.Trim(),
                    estado = form.estado,
                    tramos = tramos
                };

                await _context.Itinerarios.InsertOneAsync(nuevo);
                TempData["Exito"] = $"Itinerario {nuevo.referencia} registrado con {nuevo.tramos.Count} tramo(s).";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al crear itinerario.");
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el itinerario"));
                await CargarListasAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear itinerario.");
                ModelState.AddModelError("", "Ocurrió un error inesperado al guardar el itinerario.");
                await CargarListasAsync(form);
                return View(form);
            }
        }

        [AutorizarPermiso("Itinerarios", "Actualizar")]
        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var itinerario = await _context.Itinerarios.Find(i => i._id == id).FirstOrDefaultAsync();
                if (itinerario == null) return NotFound();

                itinerario.vuelosSeleccionados = itinerario.tramos.OrderBy(t => t.orden).Select(t => t.vueloId).ToList();
                await CargarListasAsync(itinerario);
                return View(itinerario);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar itinerario {Id} para edición.", id);
                TempData["Error"] = "No se pudo cargar el itinerario seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Itinerarios", "Actualizar")]
        public async Task<IActionResult> Edit(string id, [Bind("_id,referencia,nombre,estado,vuelosSeleccionados")] Itinerario form)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _) || id != form._id)
                return NotFound();

            try
            {
                var original = await _context.Itinerarios.Find(i => i._id == id).FirstOrDefaultAsync();
                if (original == null) return NotFound();

                form.referencia = (form.referencia ?? string.Empty).Trim().ToUpperInvariant();
                var dup = await _context.Itinerarios.Find(i => i.referencia == form.referencia && i._id != id).AnyAsync();
                if (dup)
                    ModelState.AddModelError(nameof(Itinerario.referencia), "Ya existe otro itinerario con esa referencia.");

                var vuelosValidos = await ValidarYObtenerVuelosTramosAsync(form.vuelosSeleccionados);

                if (!ModelState.IsValid)
                {
                    await CargarListasAsync(form);
                    return View(form);
                }

                var todosIt = await _context.Itinerarios.Find(Builders<Itinerario>.Filter.Empty).ToListAsync();
                int maxTramoId = todosIt.SelectMany(i => i.tramos).Select(t => t.idSql).DefaultIfEmpty(0).Max();

                original.referencia = form.referencia;
                original.nombre = form.nombre.Trim();
                original.estado = form.estado;
                original.tramos = vuelosValidos.Select((v, idx) => new TramoItinerario
                {
                    idSql = maxTramoId + idx + 1,
                    orden = idx + 1,
                    vueloId = v._id
                }).ToList();

                await _context.Itinerarios.ReplaceOneAsync(i => i._id == id, original);
                TempData["Exito"] = $"Itinerario {original.referencia} actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al actualizar itinerario {Id}.", id);
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el itinerario"));
                await CargarListasAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al actualizar itinerario {Id}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar el itinerario.");
                await CargarListasAsync(form);
                return View(form);
            }
        }

        [AutorizarPermiso("Itinerarios", "Eliminar")]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var itinerario = await _context.Itinerarios.Find(i => i._id == id).FirstOrDefaultAsync();
                if (itinerario == null) return NotFound();
                return View(itinerario);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar itinerario {Id} para eliminación.", id);
                TempData["Error"] = "No se pudo cargar el itinerario seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Itinerarios", "Eliminar")]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var itinerario = await _context.Itinerarios.Find(i => i._id == id).FirstOrDefaultAsync();
                if (itinerario == null) return NotFound();

                await _context.Itinerarios.DeleteOneAsync(i => i._id == id);
                TempData["Exito"] = $"Itinerario {itinerario.referencia} eliminado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar itinerario {Id}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar el itinerario.";
                return RedirectToAction(nameof(Index));
            }
        }

        private async Task<List<Vuelo>> ValidarYObtenerVuelosTramosAsync(List<string>? vuelosIds)
        {
            var idsLimpios = (vuelosIds ?? new List<string>())
                .Where(x => !string.IsNullOrWhiteSpace(x) && ObjectId.TryParse(x, out _))
                .Distinct()
                .ToList();

            if (idsLimpios.Count == 0)
            {
                ModelState.AddModelError("", "Debe seleccionar al menos un vuelo para el itinerario.");
                return new List<Vuelo>();
            }

            var vuelosDb = await _context.Vuelos.Find(v => idsLimpios.Contains(v._id)).ToListAsync();
            var vuelosOrdenados = vuelosDb
                .OrderBy(v => v.fechaOperacion)
                .ThenBy(v => v.frecuencia.horaSalida)
                .ToList();

            var errorContinuidad = Itinerario.ValidarContinuidadTramos(vuelosOrdenados);
            if (errorContinuidad != null)
            {
                ModelState.AddModelError("", errorContinuidad);
            }

            return vuelosOrdenados;
        }

        private async Task CargarListasAsync(Itinerario form)
        {
            var estados = await _context.Catalogos.Find(c => c.tipo == "EstadoItinerario").SortBy(c => c.codigo).ToListAsync();
            ViewData["EstadosItinerario"] = new SelectList(estados, "codigo", "descripcion", form.estado);

            var vuelos = await _context.Vuelos
                .Find(v => v.estado != "CANCELADO")
                .SortByDescending(v => v.fechaOperacion)
                .ThenBy(v => v.frecuencia.horaSalida)
                .ToListAsync();

            ViewBag.VuelosDisponibles = vuelos;
        }
    }
}
//********************************************
