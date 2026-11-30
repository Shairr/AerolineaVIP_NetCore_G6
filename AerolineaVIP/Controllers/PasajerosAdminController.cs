//********************************************
// Pantalla 20: CRUD Completo de Pasajeros en MongoDB (con ValidadorEcuador)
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
    public class PasajerosAdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<PasajerosAdminController> _logger;

        public PasajerosAdminController(AerolineaMongoContext context, ILogger<PasajerosAdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [AutorizarPermiso("Pasajeros", "Ver")]
        public async Task<IActionResult> Index(string? busqueda)
        {
            try
            {
                var filtro = Builders<Pasajero>.Filter.Empty;
                if (!string.IsNullOrWhiteSpace(busqueda))
                {
                    var b = busqueda.Trim();
                    var regex = new BsonRegularExpression(b, "i");
                    filtro = Builders<Pasajero>.Filter.Or(
                        Builders<Pasajero>.Filter.Regex(p => p.numeroDocumento, regex),
                        Builders<Pasajero>.Filter.Regex(p => p.nombres, regex),
                        Builders<Pasajero>.Filter.Regex(p => p.apellidos, regex),
                        Builders<Pasajero>.Filter.Regex(p => p.correo, regex)
                    );
                }

                var pasajeros = await _context.Pasajeros
                    .Find(filtro)
                    .SortBy(p => p.apellidos)
                    .ThenBy(p => p.nombres)
                    .ToListAsync();

                ViewBag.Busqueda = busqueda;
                return View(pasajeros);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al listar pasajeros.");
                TempData["Error"] = "No se pudo cargar el listado de pasajeros.";
                return View(new List<Pasajero>());
            }
        }

        [AutorizarPermiso("Pasajeros", "Ver")]
        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var pasajero = await _context.Pasajeros.Find(p => p._id == id).FirstOrDefaultAsync();
                if (pasajero == null) return NotFound();

                var asignaciones = await _context.Asignaciones
                    .Find(a => a.pasajeroId == id)
                    .SortByDescending(a => a.fechaAsignacion)
                    .ToListAsync();

                var vueloIds = asignaciones.Select(a => a.vueloId).Distinct().ToList();
                var vuelos = vueloIds.Count > 0
                    ? await _context.Vuelos.Find(v => vueloIds.Contains(v._id)).ToListAsync()
                    : new List<Vuelo>();
                var mapaVuelos = vuelos.ToDictionary(v => v._id);

                foreach (var asig in asignaciones)
                {
                    if (mapaVuelos.TryGetValue(asig.vueloId, out var v))
                        asig.VueloDetalle = v;
                }

                ViewBag.Asignaciones = asignaciones;
                return View(pasajero);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar detalles del pasajero {Id}.", id);
                TempData["Error"] = "No se pudieron cargar los detalles del pasajero.";
                return RedirectToAction(nameof(Index));
            }
        }

        [AutorizarPermiso("Pasajeros", "Crear")]
        public async Task<IActionResult> Create()
        {
            try
            {
                var form = new Pasajero { tipoDocumentoCodigo = "CEDULA" };
                await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar formulario de nuevo pasajero.");
                TempData["Error"] = "No se pudo abrir el formulario de pasajero.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Pasajeros", "Crear")]
        public async Task<IActionResult> Create([Bind("tipoDocumentoCodigo,numeroDocumento,nombres,apellidos,fechaNacimiento,correo,telefono")] Pasajero form)
        {
            try
            {
                if (ModelState.IsValid)
                {
                    var errorNegocio = form.ValidarReglasNegocio();
                    if (errorNegocio != null)
                    {
                        ModelState.AddModelError("", errorNegocio);
                    }
                }

                var tipoCat = await _context.Catalogos
                    .Find(c => c.tipo == "TipoDocumentoIdentidad" && c.codigo == form.tipoDocumentoCodigo)
                    .FirstOrDefaultAsync();
                if (tipoCat == null)
                {
                    ModelState.AddModelError(nameof(Pasajero.tipoDocumentoCodigo), "Seleccione un tipo de documento válido.");
                }

                if (tipoCat != null)
                {
                    var duplicado = await _context.Pasajeros
                        .Find(p => p.tipoDocumento.codigo == tipoCat.codigo && p.numeroDocumento == form.numeroDocumento)
                        .AnyAsync();
                    if (duplicado)
                    {
                        ModelState.AddModelError(nameof(Pasajero.numeroDocumento), "Ya existe un pasajero registrado con ese documento.");
                    }
                }

                if (!ModelState.IsValid || tipoCat == null)
                {
                    await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                    return View(form);
                }

                var ultimo = await _context.Pasajeros
                    .Find(Builders<Pasajero>.Filter.Empty)
                    .SortByDescending(p => p.idSql)
                    .FirstOrDefaultAsync();

                var nuevo = new Pasajero
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = (ultimo?.idSql ?? 0) + 1,
                    tipoDocumento = new TipoDocumentoEmb { codigo = tipoCat.codigo, descripcion = tipoCat.descripcion },
                    numeroDocumento = form.numeroDocumento,
                    nombres = form.nombres,
                    apellidos = form.apellidos,
                    fechaNacimiento = form.fechaNacimiento.HasValue ? DateTime.SpecifyKind(form.fechaNacimiento.Value.Date, DateTimeKind.Utc) : null,
                    correo = string.IsNullOrWhiteSpace(form.correo) ? null : form.correo,
                    telefono = string.IsNullOrWhiteSpace(form.telefono) ? null : form.telefono,
                    fechaRegistro = DateTime.UtcNow
                };

                await _context.Pasajeros.InsertOneAsync(nuevo);
                TempData["Exito"] = $"Pasajero {nuevo.NombreCompleto} registrado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al crear pasajero.");
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el pasajero"));
                await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear pasajero.");
                ModelState.AddModelError("", "Ocurrió un error inesperado al guardar el pasajero.");
                await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                return View(form);
            }
        }

        [AutorizarPermiso("Pasajeros", "Actualizar")]
        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var pasajero = await _context.Pasajeros.Find(p => p._id == id).FirstOrDefaultAsync();
                if (pasajero == null) return NotFound();

                pasajero.tipoDocumentoCodigo = pasajero.tipoDocumento.codigo;
                await CargarTiposDocumentoAsync(pasajero.tipoDocumentoCodigo);
                return View(pasajero);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar pasajero {Id} para edición.", id);
                TempData["Error"] = "No se pudo cargar el pasajero seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Pasajeros", "Actualizar")]
        public async Task<IActionResult> Edit(string id, [Bind("_id,tipoDocumentoCodigo,numeroDocumento,nombres,apellidos,fechaNacimiento,correo,telefono")] Pasajero form)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _) || id != form._id)
                return NotFound();

            try
            {
                var original = await _context.Pasajeros.Find(p => p._id == id).FirstOrDefaultAsync();
                if (original == null) return NotFound();

                if (ModelState.IsValid)
                {
                    var errorNegocio = form.ValidarReglasNegocio();
                    if (errorNegocio != null)
                        ModelState.AddModelError("", errorNegocio);
                }

                var tipoCat = await _context.Catalogos
                    .Find(c => c.tipo == "TipoDocumentoIdentidad" && c.codigo == form.tipoDocumentoCodigo)
                    .FirstOrDefaultAsync();
                if (tipoCat == null)
                    ModelState.AddModelError(nameof(Pasajero.tipoDocumentoCodigo), "Seleccione un tipo de documento válido.");

                if (tipoCat != null)
                {
                    var duplicado = await _context.Pasajeros
                        .Find(p => p.tipoDocumento.codigo == tipoCat.codigo && p.numeroDocumento == form.numeroDocumento && p._id != id)
                        .AnyAsync();
                    if (duplicado)
                        ModelState.AddModelError(nameof(Pasajero.numeroDocumento), "Ya existe otro pasajero con ese documento.");
                }

                if (!ModelState.IsValid || tipoCat == null)
                {
                    await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                    return View(form);
                }

                original.tipoDocumento = new TipoDocumentoEmb { codigo = tipoCat.codigo, descripcion = tipoCat.descripcion };
                original.numeroDocumento = form.numeroDocumento;
                original.nombres = form.nombres;
                original.apellidos = form.apellidos;
                original.fechaNacimiento = form.fechaNacimiento.HasValue ? DateTime.SpecifyKind(form.fechaNacimiento.Value.Date, DateTimeKind.Utc) : null;
                original.correo = string.IsNullOrWhiteSpace(form.correo) ? null : form.correo;
                original.telefono = string.IsNullOrWhiteSpace(form.telefono) ? null : form.telefono;

                await _context.Pasajeros.ReplaceOneAsync(p => p._id == id, original);
                TempData["Exito"] = $"Pasajero {original.NombreCompleto} actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al actualizar pasajero {Id}.", id);
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el pasajero"));
                await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al actualizar pasajero {Id}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar el pasajero.");
                await CargarTiposDocumentoAsync(form.tipoDocumentoCodigo);
                return View(form);
            }
        }

        [AutorizarPermiso("Pasajeros", "Eliminar")]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var pasajero = await _context.Pasajeros.Find(p => p._id == id).FirstOrDefaultAsync();
                if (pasajero == null) return NotFound();
                return View(pasajero);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar pasajero {Id} para eliminación.", id);
                TempData["Error"] = "No se pudo cargar el pasajero seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Pasajeros", "Eliminar")]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var pasajero = await _context.Pasajeros.Find(p => p._id == id).FirstOrDefaultAsync();
                if (pasajero == null) return NotFound();

                var tieneAsignaciones = await _context.Asignaciones
                    .Find(a => a.pasajeroId == id)
                    .AnyAsync();
                if (tieneAsignaciones)
                {
                    ModelState.AddModelError("", "No se puede eliminar: el pasajero tiene reservas o asignaciones de vuelo registradas.");
                    return View("Delete", pasajero);
                }

                await _context.Pasajeros.DeleteOneAsync(p => p._id == id);
                TempData["Exito"] = $"Pasajero {pasajero.NombreCompleto} eliminado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar pasajero {Id}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar el pasajero.";
                return RedirectToAction(nameof(Index));
            }
        }

        private async Task CargarTiposDocumentoAsync(string? seleccionado)
        {
            var tipos = await _context.Catalogos
                .Find(c => c.tipo == "TipoDocumentoIdentidad")
                .SortBy(c => c.codigo)
                .ToListAsync();
            ViewData["TiposDocumento"] = new SelectList(tipos, "codigo", "descripcion", seleccionado);
        }
    }
}
//********************************************
