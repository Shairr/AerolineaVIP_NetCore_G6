//********************************************
// CRUD Completo de Aeropuertos en MongoDB
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Filters;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    [Authorize]
    public class AeropuertosAdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<AeropuertosAdminController> _logger;

        public AeropuertosAdminController(AerolineaMongoContext context, ILogger<AeropuertosAdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [AutorizarPermiso("Aeropuertos", "Ver")]
        public async Task<IActionResult> Index()
        {
            try
            {
                var aeropuertos = await _context.Aeropuertos
                    .Find(Builders<Aeropuerto>.Filter.Empty)
                    .SortBy(a => a.codigoIATA)
                    .ToListAsync();
                return View(aeropuertos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar aeropuertos.");
                TempData["Error"] = "No se pudo cargar el listado de aeropuertos.";
                return View(new List<Aeropuerto>());
            }
        }

        [AutorizarPermiso("Aeropuertos", "Ver")]
        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeropuerto = await _context.Aeropuertos.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeropuerto == null) return NotFound();
                return View(aeropuerto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al ver detalle de aeropuerto {Id}.", id);
                TempData["Error"] = "No se pudo cargar el detalle del aeropuerto.";
                return RedirectToAction(nameof(Index));
            }
        }

        [AutorizarPermiso("Aeropuertos", "Crear")]
        public IActionResult Create()
        {
            return View(new Aeropuerto { activo = true });
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Aeropuertos", "Crear")]
        public async Task<IActionResult> Create([Bind("codigoIATA,nombre,localidad,activo")] Aeropuerto form)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(form.codigoIATA))
                    form.codigoIATA = form.codigoIATA.Trim().ToUpperInvariant();

                var existe = await _context.Aeropuertos.Find(a => a.codigoIATA == form.codigoIATA).AnyAsync();
                if (existe)
                    ModelState.AddModelError(nameof(Aeropuerto.codigoIATA), "Ya existe un aeropuerto con ese código IATA.");

                if (!ModelState.IsValid) return View(form);

                var ultimo = await _context.Aeropuertos.Find(Builders<Aeropuerto>.Filter.Empty).SortByDescending(a => a.idSql).FirstOrDefaultAsync();

                var nuevo = new Aeropuerto
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = (ultimo?.idSql ?? 0) + 1,
                    codigoIATA = form.codigoIATA,
                    nombre = form.nombre.Trim(),
                    localidad = form.localidad.Trim(),
                    activo = form.activo
                };

                await _context.Aeropuertos.InsertOneAsync(nuevo);
                TempData["Exito"] = $"Aeropuerto {nuevo.codigoIATA} registrado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al crear aeropuerto.");
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el aeropuerto"));
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear aeropuerto.");
                ModelState.AddModelError("", "Ocurrió un error inesperado al guardar el aeropuerto.");
                return View(form);
            }
        }

        [AutorizarPermiso("Aeropuertos", "Actualizar")]
        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeropuerto = await _context.Aeropuertos.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeropuerto == null) return NotFound();
                return View(aeropuerto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar aeropuerto {Id} para edición.", id);
                TempData["Error"] = "No se pudo cargar el aeropuerto seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Aeropuertos", "Actualizar")]
        public async Task<IActionResult> Edit(string id, [Bind("_id,codigoIATA,nombre,localidad,activo")] Aeropuerto form)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _) || id != form._id)
                return NotFound();

            try
            {
                var original = await _context.Aeropuertos.Find(a => a._id == id).FirstOrDefaultAsync();
                if (original == null) return NotFound();

                form.codigoIATA = (form.codigoIATA ?? string.Empty).Trim().ToUpperInvariant();
                var duplicado = await _context.Aeropuertos.Find(a => a.codigoIATA == form.codigoIATA && a._id != id).AnyAsync();
                if (duplicado)
                    ModelState.AddModelError(nameof(Aeropuerto.codigoIATA), "Ya existe otro aeropuerto con ese código IATA.");

                if (!ModelState.IsValid) return View(form);

                original.codigoIATA = form.codigoIATA;
                original.nombre = form.nombre.Trim();
                original.localidad = form.localidad.Trim();
                original.activo = form.activo;

                await _context.Aeropuertos.ReplaceOneAsync(a => a._id == id, original);
                TempData["Exito"] = $"Aeropuerto {original.codigoIATA} actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al actualizar aeropuerto {Id}.", id);
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el aeropuerto"));
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al actualizar aeropuerto {Id}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar el aeropuerto.");
                return View(form);
            }
        }

        [AutorizarPermiso("Aeropuertos", "Eliminar")]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeropuerto = await _context.Aeropuertos.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeropuerto == null) return NotFound();
                return View(aeropuerto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar aeropuerto {Id} para eliminación.", id);
                TempData["Error"] = "No se pudo cargar el aeropuerto seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Aeropuertos", "Eliminar")]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeropuerto = await _context.Aeropuertos.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeropuerto == null) return NotFound();

                var enRuta = await _context.Rutas
                    .Find(r => r.origen.aeropuertoId == id || r.destino.aeropuertoId == id)
                    .AnyAsync();
                if (enRuta)
                {
                    ModelState.AddModelError("", "No se puede eliminar: el aeropuerto es utilizado en rutas registradas.");
                    return View("Delete", aeropuerto);
                }

                await _context.Aeropuertos.DeleteOneAsync(a => a._id == id);
                TempData["Exito"] = $"Aeropuerto {aeropuerto.codigoIATA} eliminado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar aeropuerto {Id}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar el aeropuerto.";
                return RedirectToAction(nameof(Index));
            }
        }
    }
}
//********************************************
