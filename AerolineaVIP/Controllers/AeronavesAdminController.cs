//********************************************
// Pantalla 19: CRUD Completo de Aeronaves en MongoDB (Flota Phenom 300E)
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
    public class AeronavesAdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<AeronavesAdminController> _logger;

        public AeronavesAdminController(AerolineaMongoContext context, ILogger<AeronavesAdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [AutorizarPermiso("Aeronaves", "Ver")]
        public async Task<IActionResult> Index()
        {
            try
            {
                var aeronaves = await _context.Aeronaves
                    .Find(Builders<Aeronave>.Filter.Empty)
                    .SortBy(a => a.matricula)
                    .ToListAsync();

                var vuelos = await _context.Vuelos
                    .Find(v => v.aeronave != null)
                    .ToListAsync();

                var conteoPorAeronave = vuelos
                    .GroupBy(v => v.aeronave!.aeronaveId)
                    .ToDictionary(g => g.Key, g => g.Count());

                foreach (var aero in aeronaves)
                {
                    aero.TotalVuelosAsignados = conteoPorAeronave.GetValueOrDefault(aero._id, 0);
                }

                return View(aeronaves);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar aeronaves.");
                TempData["Error"] = "No se pudo cargar la flota de aeronaves.";
                return View(new List<Aeronave>());
            }
        }

        [AutorizarPermiso("Aeronaves", "Ver")]
        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeronave = await _context.Aeronaves.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeronave == null) return NotFound();

                var vuelosAsignados = await _context.Vuelos
                    .Find(v => v.aeronave != null && v.aeronave.aeronaveId == id)
                    .SortByDescending(v => v.fechaOperacion)
                    .Limit(12)
                    .ToListAsync();

                aeronave.TotalVuelosAsignados = vuelosAsignados.Count;
                ViewBag.VuelosAsignados = vuelosAsignados;
                return View(aeronave);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar detalle de aeronave {Id}.", id);
                TempData["Error"] = "No se pudo cargar el detalle de la aeronave.";
                return RedirectToAction(nameof(Index));
            }
        }

        [AutorizarPermiso("Aeronaves", "Crear")]
        public async Task<IActionResult> Create()
        {
            try
            {
                var form = new Aeronave
                {
                    estado = "DISPONIBLE",
                    fabricanteForm = "Embraer",
                    modeloNombreForm = "Phenom 300E",
                    capacidadAsientosForm = 7
                };
                await CargarEstadosAsync(form.estado);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al abrir formulario de creación de aeronave.");
                TempData["Error"] = "No se pudo abrir el formulario de aeronave.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Aeronaves", "Crear")]
        public async Task<IActionResult> Create([Bind("matricula,estado,fabricanteForm,modeloNombreForm,capacidadAsientosForm")] Aeronave form)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(form.matricula))
                {
                    form.matricula = form.matricula.Trim().ToUpperInvariant();
                }

                if (form.capacidadAsientosForm != 7)
                {
                    ModelState.AddModelError(nameof(Aeronave.capacidadAsientosForm),
                        "Por especificación operativa de Aerolínea VIP (RT-01), la capacidad de cada aeronave Embraer Phenom 300E es de 7 asientos.");
                }

                var existeMatricula = await _context.Aeronaves
                    .Find(a => a.matricula == form.matricula)
                    .AnyAsync();
                if (existeMatricula)
                {
                    ModelState.AddModelError(nameof(Aeronave.matricula), "Ya existe una aeronave con esa matrícula.");
                }

                if (!ModelState.IsValid)
                {
                    await CargarEstadosAsync(form.estado);
                    return View(form);
                }

                var ultima = await _context.Aeronaves
                    .Find(Builders<Aeronave>.Filter.Empty)
                    .SortByDescending(a => a.idSql)
                    .FirstOrDefaultAsync();

                var nueva = new Aeronave
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = (ultima?.idSql ?? 0) + 1,
                    matricula = form.matricula,
                    estado = form.estado,
                    modelo = new ModeloAeronave
                    {
                        idSql = 1,
                        fabricante = form.fabricanteForm?.Trim() ?? "Embraer",
                        nombre = form.modeloNombreForm?.Trim() ?? "Phenom 300E",
                        capacidadAsientos = 7
                    },
                    asientos = Aeronave.GenerarAsientosPhenom300E()
                };

                await _context.Aeronaves.InsertOneAsync(nueva);
                TempData["Exito"] = $"Aeronave {nueva.matricula} registrada correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al crear aeronave.");
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "la aeronave"));
                await CargarEstadosAsync(form.estado);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear aeronave.");
                ModelState.AddModelError("", "Ocurrió un error inesperado al registrar la aeronave.");
                await CargarEstadosAsync(form.estado);
                return View(form);
            }
        }

        [AutorizarPermiso("Aeronaves", "Actualizar")]
        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeronave = await _context.Aeronaves.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeronave == null) return NotFound();

                aeronave.fabricanteForm = aeronave.modelo.fabricante;
                aeronave.modeloNombreForm = aeronave.modelo.nombre;
                aeronave.capacidadAsientosForm = aeronave.modelo.capacidadAsientos;

                await CargarEstadosAsync(aeronave.estado);
                return View(aeronave);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar aeronave {Id} para edición.", id);
                TempData["Error"] = "No se pudo cargar la aeronave seleccionada.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Aeronaves", "Actualizar")]
        public async Task<IActionResult> Edit(string id, [Bind("_id,matricula,estado,fabricanteForm,modeloNombreForm,capacidadAsientosForm")] Aeronave form)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _) || id != form._id)
                return NotFound();

            try
            {
                var original = await _context.Aeronaves.Find(a => a._id == id).FirstOrDefaultAsync();
                if (original == null) return NotFound();

                form.matricula = (form.matricula ?? string.Empty).Trim().ToUpperInvariant();
                if (form.capacidadAsientosForm != 7)
                {
                    ModelState.AddModelError(nameof(Aeronave.capacidadAsientosForm),
                        "La capacidad operativa debe mantenerse en 7 asientos (RT-01).");
                }

                var duplicada = await _context.Aeronaves
                    .Find(a => a.matricula == form.matricula && a._id != id)
                    .AnyAsync();
                if (duplicada)
                {
                    ModelState.AddModelError(nameof(Aeronave.matricula), "Ya existe otra aeronave con esa matrícula.");
                }

                if (!ModelState.IsValid)
                {
                    await CargarEstadosAsync(form.estado);
                    return View(form);
                }

                // Preservación inmutable de _id, idSql y asientos[]
                original.matricula = form.matricula;
                original.estado = form.estado;
                original.modelo = new ModeloAeronave
                {
                    idSql = original.modelo.idSql,
                    fabricante = form.fabricanteForm?.Trim() ?? original.modelo.fabricante,
                    nombre = form.modeloNombreForm?.Trim() ?? original.modelo.nombre,
                    capacidadAsientos = 7
                };

                await _context.Aeronaves.ReplaceOneAsync(a => a._id == id, original);
                TempData["Exito"] = $"Aeronave {original.matricula} actualizada correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al actualizar aeronave {Id}.", id);
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "la aeronave"));
                await CargarEstadosAsync(form.estado);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al actualizar aeronave {Id}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar la aeronave.");
                await CargarEstadosAsync(form.estado);
                return View(form);
            }
        }

        [AutorizarPermiso("Aeronaves", "Eliminar")]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeronave = await _context.Aeronaves.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeronave == null) return NotFound();
                return View(aeronave);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar aeronave {Id} para eliminación.", id);
                TempData["Error"] = "No se pudo cargar la aeronave seleccionada.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Aeronaves", "Eliminar")]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var aeronave = await _context.Aeronaves.Find(a => a._id == id).FirstOrDefaultAsync();
                if (aeronave == null) return NotFound();

                var tieneVuelos = await _context.Vuelos
                    .Find(v => v.aeronave != null && v.aeronave.aeronaveId == id)
                    .AnyAsync();

                if (tieneVuelos)
                {
                    ModelState.AddModelError("", "No se puede eliminar la aeronave porque tiene vuelos asignados en MongoDB.");
                    return View("Delete", aeronave);
                }

                await _context.Aeronaves.DeleteOneAsync(a => a._id == id);
                TempData["Exito"] = $"Aeronave {aeronave.matricula} eliminada correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar aeronave {Id}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar la aeronave.";
                return RedirectToAction(nameof(Index));
            }
        }

        private async Task CargarEstadosAsync(string? seleccionado)
        {
            var estados = await _context.Catalogos
                .Find(c => c.tipo == "EstadoAeronave")
                .SortBy(c => c.codigo)
                .ToListAsync();
            ViewData["EstadosAeronave"] = new SelectList(estados, "codigo", "descripcion", seleccionado);
        }
    }
}
//********************************************
