//********************************************
// Pantalla 18: CRUD Completo de Vuelos en MongoDB
// (Basado estrictamente en Guia_2_CRUD_Vuelos_AerolineaVIP y 02_guia_gestion_roles)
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
    public class VuelosAdminController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly ILogger<VuelosAdminController> _logger;
        private static readonly string[] Dias = { "", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo" };

        public VuelosAdminController(AerolineaMongoContext context, ILogger<VuelosAdminController> logger)
        {
            _context = context;
            _logger = logger;
        }

        // GET: VuelosAdmin
        [AutorizarPermiso("Vuelos", "Ver")]
        public async Task<IActionResult> Index(string? rutaFiltro, string? estadoFiltro, DateTime? fechaFiltro)
        {
            try
            {
                var builder = Builders<Vuelo>.Filter;
                var filtro = builder.Empty;

                if (!string.IsNullOrWhiteSpace(rutaFiltro) && ObjectId.TryParse(rutaFiltro, out _))
                {
                    filtro &= builder.Eq(v => v.ruta.rutaId, rutaFiltro);
                }

                if (!string.IsNullOrWhiteSpace(estadoFiltro))
                {
                    filtro &= builder.Eq(v => v.estado, estadoFiltro);
                }

                if (fechaFiltro.HasValue)
                {
                    var fechaUtc = DateTime.SpecifyKind(fechaFiltro.Value.Date, DateTimeKind.Utc);
                    filtro &= builder.Eq(v => v.fechaOperacion, fechaUtc);
                }

                var vuelos = await _context.Vuelos
                    .Find(filtro)
                    .SortByDescending(v => v.fechaOperacion)
                    .ToListAsync();

                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.Empty);
                Vuelo.CalcularOcupacion(vuelos, asignaciones);

                var rutas = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).SortBy(r => r.idSql).ToListAsync();
                ViewBag.RutasFiltro = new SelectList(
                    rutas.Select(r => new { Id = r._id, Texto = $"{r.origen.codigoIATA} → {r.destino.codigoIATA} ({r.origen.localidad} - {r.destino.localidad})" }),
                    "Id", "Texto", rutaFiltro);

                var estados = await _context.Catalogos.Find(c => c.tipo == "EstadoVuelo").SortBy(c => c.codigo).ToListAsync();
                ViewBag.EstadosFiltro = new SelectList(estados, "codigo", "descripcion", estadoFiltro);
                ViewBag.FechaFiltro = fechaFiltro?.ToString("yyyy-MM-dd");

                return View(vuelos);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar el listado de vuelos en MongoDB.");
                TempData["Error"] = "No se pudo cargar el listado de vuelos.";
                return View(new List<Vuelo>());
            }
        }

        // GET: VuelosAdmin/Details/{id}
        [AutorizarPermiso("Vuelos", "Ver")]
        public async Task<IActionResult> Details(string id)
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
                return View(vuelo);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al obtener detalles del vuelo {VueloId}.", id);
                TempData["Error"] = "No se pudieron cargar los detalles del vuelo.";
                return RedirectToAction(nameof(Index));
            }
        }

        // GET: VuelosAdmin/Create
        [AutorizarPermiso("Vuelos", "Crear")]
        public async Task<IActionResult> Create()
        {
            try
            {
                var form = new Vuelo { fechaOperacion = DateTime.Today, estado = "PROGRAMADO" };
                await CargarListasAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar formulario de creación de vuelo.");
                TempData["Error"] = "No se pudo cargar el formulario de nuevo vuelo.";
                return RedirectToAction(nameof(Index));
            }
        }

        // POST: VuelosAdmin/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Vuelos", "Crear")]
        public async Task<IActionResult> Create([Bind("frecuenciaIdSql,fechaOperacion,aeronaveId,estado")] Vuelo form)
        {
            try
            {
                Vuelo? vuelo = null;
                if (ModelState.IsValid)
                {
                    vuelo = await ArmarVueloAsync(form, null);
                }

                if (!ModelState.IsValid || vuelo == null)
                {
                    await CargarListasAsync(form);
                    return View(form);
                }

                var ultimo = await _context.Vuelos
                    .Find(Builders<Vuelo>.Filter.Empty)
                    .SortByDescending(v => v.idSql)
                    .FirstOrDefaultAsync();
                vuelo.idSql = (ultimo?.idSql ?? 0) + 1;

                await _context.Vuelos.InsertOneAsync(vuelo);
                TempData["Exito"] = $"Vuelo {vuelo.CodigoVuelo} ({vuelo.RutaTexto} · {vuelo.FechaTexto}) creado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error de escritura MongoDB al crear vuelo.");
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el vuelo"));
                await CargarListasAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al crear vuelo.");
                ModelState.AddModelError("", "Ocurrió un error inesperado al guardar el vuelo.");
                await CargarListasAsync(form);
                return View(form);
            }
        }

        // GET: VuelosAdmin/Edit/{id}
        [AutorizarPermiso("Vuelos", "Actualizar")]
        public async Task<IActionResult> Edit(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == id).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();

                vuelo.frecuenciaIdSql = vuelo.frecuencia.idSql;
                vuelo.aeronaveId = vuelo.aeronave?.aeronaveId;
                vuelo.fechaOperacion = vuelo.fechaOperacion.Date;

                await CargarListasAsync(vuelo);
                return View(vuelo);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar vuelo {VueloId} para edición.", id);
                TempData["Error"] = "No se pudo cargar el vuelo seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        // POST: VuelosAdmin/Edit/{id}
        [HttpPost]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Vuelos", "Actualizar")]
        public async Task<IActionResult> Edit(string id, [Bind("_id,frecuenciaIdSql,fechaOperacion,aeronaveId,estado")] Vuelo form)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _) || id != form._id)
                return NotFound();

            try
            {
                var original = await _context.Vuelos.Find(v => v._id == id).FirstOrDefaultAsync();
                if (original == null) return NotFound();

                Vuelo? vuelo = null;
                if (ModelState.IsValid)
                {
                    vuelo = await ArmarVueloAsync(form, original);
                }

                if (!ModelState.IsValid || vuelo == null)
                {
                    await CargarListasAsync(form);
                    return View(form);
                }

                var resultado = await _context.Vuelos.ReplaceOneAsync(v => v._id == id, vuelo);
                if (resultado.MatchedCount == 0) return NotFound();

                TempData["Exito"] = $"Vuelo {vuelo.CodigoVuelo} actualizado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al actualizar vuelo {VueloId}.", id);
                ModelState.AddModelError("", AerolineaMongoContext.TraducirErrorMongo(ex, "el vuelo"));
                await CargarListasAsync(form);
                return View(form);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al actualizar vuelo {VueloId}.", id);
                ModelState.AddModelError("", "Ocurrió un error inesperado al actualizar el vuelo.");
                await CargarListasAsync(form);
                return View(form);
            }
        }

        // GET: VuelosAdmin/Delete/{id}
        [AutorizarPermiso("Vuelos", "Eliminar")]
        public async Task<IActionResult> Delete(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == id).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();
                return View(vuelo);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar vuelo {VueloId} para eliminación.", id);
                TempData["Error"] = "No se pudo cargar el vuelo seleccionado.";
                return RedirectToAction(nameof(Index));
            }
        }

        // POST: VuelosAdmin/Delete/{id}
        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        [AutorizarPermiso("Vuelos", "Eliminar")]
        public async Task<IActionResult> DeleteConfirmed(string id)
        {
            if (string.IsNullOrEmpty(id) || !ObjectId.TryParse(id, out _))
                return NotFound();

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == id).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();

                var tieneAsignaciones = await TieneAsignacionesAsync(id);
                var enItinerario = await _context.Itinerarios
                    .Find(Builders<Itinerario>.Filter.ElemMatch(i => i.tramos, t => t.vueloId == id))
                    .AnyAsync();

                if (tieneAsignaciones || enItinerario)
                {
                    ModelState.AddModelError("", "No se puede eliminar: el vuelo tiene asientos asignados o forma parte de un itinerario.");
                    return View("Delete", vuelo);
                }

                await _context.Vuelos.DeleteOneAsync(v => v._id == id);
                TempData["Exito"] = $"Vuelo {vuelo.CodigoVuelo} eliminado correctamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al eliminar vuelo {VueloId}.", id);
                TempData["Error"] = "Ocurrió un error inesperado al eliminar el vuelo.";
                return RedirectToAction(nameof(Index));
            }
        }

        private async Task CargarListasAsync(Vuelo form)
        {
            var rutas = await _context.Rutas.Find(Builders<Ruta>.Filter.Empty).ToListAsync();
            var frecuencias = rutas
                .SelectMany(r => r.frecuencias.Select(f => new { r, f }))
                .OrderBy(x => x.f.diaSemana).ThenBy(x => x.f.horaSalida)
                .Select(x => new
                {
                    Id = x.f.idSql,
                    Texto = x.r.origen.codigoIATA + " → " + x.r.destino.codigoIATA + " · " + Dias[x.f.diaSemana]
                            + " · " + Hora(x.f.horaSalida) + " - " + Hora(x.f.horaLlegada)
                            + (x.f.activa && x.r.activa ? "" : " (inactiva)")
                });
            ViewData["Frecuencias"] = new SelectList(frecuencias, "Id", "Texto", form.frecuenciaIdSql);

            var aeronaves = await _context.Aeronaves.Find(Builders<Aeronave>.Filter.Empty).SortBy(a => a.matricula).ToListAsync();
            ViewData["Aeronaves"] = new SelectList(
                aeronaves.Select(a => new
                {
                    Id = a._id,
                    Texto = a.matricula + " · " + a.modelo.fabricante + " " + a.modelo.nombre
                            + (a.estado == "DISPONIBLE" ? "" : " (no disponible)")
                }),
                "Id", "Texto", form.aeronaveId);

            var estados = await _context.Catalogos.Find(c => c.tipo == "EstadoVuelo").SortBy(c => c.descripcion).ToListAsync();
            ViewData["Estados"] = new SelectList(estados, "codigo", "descripcion", form.estado);
        }

        private async Task<Vuelo?> ArmarVueloAsync(Vuelo form, Vuelo? original)
        {
            var ruta = await _context.Rutas
                .Find(Builders<Ruta>.Filter.ElemMatch(r => r.frecuencias, f => f.idSql == form.frecuenciaIdSql))
                .FirstOrDefaultAsync();
            if (ruta == null)
            {
                ModelState.AddModelError(nameof(Vuelo.frecuenciaIdSql), "Seleccione una frecuencia válida.");
                return null;
            }
            var frecuencia = ruta.frecuencias.First(f => f.idSql == form.frecuenciaIdSql);

            var fecha = DateTime.SpecifyKind(form.fechaOperacion.Date, DateTimeKind.Utc);
            int dia = ((int)fecha.DayOfWeek + 6) % 7 + 1;
            if (dia != frecuencia.diaSemana)
            {
                ModelState.AddModelError(nameof(Vuelo.fechaOperacion),
                    $"La fecha cae {Dias[dia]}, pero esta frecuencia opera los {Dias[frecuencia.diaSemana]} (RF-011 / RT-02).");
            }

            if (original == null && (!frecuencia.activa || !ruta.activa))
            {
                ModelState.AddModelError(nameof(Vuelo.frecuenciaIdSql), "La ruta o la frecuencia está inactiva.");
            }

            var estadoValido = await _context.Catalogos
                .Find(c => c.tipo == "EstadoVuelo" && c.codigo == form.estado)
                .AnyAsync();
            if (!estadoValido)
            {
                ModelState.AddModelError(nameof(Vuelo.estado), "Seleccione un estado válido.");
            }

            var filtroDuplicado = Builders<Vuelo>.Filter.Eq(v => v.frecuencia.idSql, frecuencia.idSql)
                                & Builders<Vuelo>.Filter.Eq(v => v.fechaOperacion, fecha);
            if (original != null)
            {
                filtroDuplicado &= Builders<Vuelo>.Filter.Ne(v => v._id, original._id);
            }
            if (await _context.Vuelos.Find(filtroDuplicado).AnyAsync())
            {
                ModelState.AddModelError(nameof(Vuelo.fechaOperacion), "Ya existe un vuelo de esta frecuencia en esa fecha.");
            }

            Aeronave? aeronave = null;
            if (!string.IsNullOrEmpty(form.aeronaveId))
            {
                if (ObjectId.TryParse(form.aeronaveId, out _))
                {
                    aeronave = await _context.Aeronaves.Find(a => a._id == form.aeronaveId).FirstOrDefaultAsync();
                }

                if (aeronave == null)
                {
                    ModelState.AddModelError(nameof(Vuelo.aeronaveId), "Seleccione una aeronave válida.");
                }
                else
                {
                    bool cambiaAeronave = original?.aeronave?.aeronaveId != aeronave._id;
                    if (cambiaAeronave && aeronave.estado != "DISPONIBLE")
                    {
                        ModelState.AddModelError(nameof(Vuelo.aeronaveId), "La aeronave seleccionada no está disponible (RF-020).");
                    }

                    if (form.estado != "CANCELADO")
                    {
                        var filtroMismoDia = Builders<Vuelo>.Filter.Eq(v => v.aeronave!.aeronaveId, aeronave._id)
                                           & Builders<Vuelo>.Filter.Eq(v => v.fechaOperacion, fecha)
                                           & Builders<Vuelo>.Filter.Ne(v => v.estado, "CANCELADO");
                        if (original != null)
                        {
                            filtroMismoDia &= Builders<Vuelo>.Filter.Ne(v => v._id, original._id);
                        }

                        var mismoDia = await _context.Vuelos.Find(filtroMismoDia).ToListAsync();
                        var salida = TimeSpan.Parse(frecuencia.horaSalida);
                        var llegada = TimeSpan.Parse(frecuencia.horaLlegada);

                        // Validar solapamiento horario + margen mínimo de turnaround de 60 min (RT-03 / DP-03)
                        var cruce = mismoDia.FirstOrDefault(o =>
                        {
                            var oSalida = TimeSpan.Parse(o.frecuencia.horaSalida);
                            var oLlegada = TimeSpan.Parse(o.frecuencia.horaLlegada);
                            bool solapa = salida < oLlegada && oSalida < llegada;
                            bool turnaroundInsuficiente =
                                (salida >= oLlegada && (salida - oLlegada).TotalMinutes < 60) ||
                                (oSalida >= llegada && (oSalida - llegada).TotalMinutes < 60);
                            return solapa || turnaroundInsuficiente;
                        });

                        if (cruce != null)
                        {
                            ModelState.AddModelError(nameof(Vuelo.aeronaveId),
                                $"Conflicto operativo (RT-03/DP-03): la aeronave {aeronave.matricula} ya tiene el vuelo {cruce.RutaTexto} de {cruce.HorarioTexto} ese día (se requieren al menos 60 min de escala).");
                        }
                    }
                }
            }

            if (original != null)
            {
                bool cambiaProgramacion = original.frecuencia.idSql != frecuencia.idSql || original.fechaOperacion != fecha;
                bool quitaAeronave = original.aeronave != null && aeronave == null;

                if ((cambiaProgramacion || quitaAeronave) && await TieneAsignacionesAsync(original._id))
                {
                    ModelState.AddModelError("",
                        "El vuelo tiene asientos asignados: no se puede cambiar su frecuencia o fecha, ni quitarle la aeronave.");
                }
            }

            if (!ModelState.IsValid) return null;

            return new Vuelo
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0,
                fechaOperacion = fecha,
                estado = form.estado,
                ruta = new RutaVuelo
                {
                    rutaId = ruta._id,
                    tarifaReferencial = ruta.tarifaReferencial,
                    origen = ruta.origen,
                    destino = ruta.destino
                },
                frecuencia = new FrecuenciaVuelo
                {
                    idSql = frecuencia.idSql,
                    diaSemana = frecuencia.diaSemana,
                    horaSalida = frecuencia.horaSalida,
                    horaLlegada = frecuencia.horaLlegada
                },
                aeronave = aeronave == null ? null : new AeronaveVuelo
                {
                    aeronaveId = aeronave._id,
                    matricula = aeronave.matricula,
                    modelo = aeronave.modelo.nombre,
                    fabricante = aeronave.modelo.fabricante,
                    capacidadAsientos = aeronave.modelo.capacidadAsientos
                }
            };
        }

        private async Task<bool> TieneAsignacionesAsync(string vueloId) =>
            await _context.Asignaciones.Find(a => a.vueloId == vueloId).AnyAsync();

        private static string Hora(string hora) => !string.IsNullOrEmpty(hora) && hora.Length >= 5 ? hora.Substring(0, 5) : hora;
    }
}
//********************************************
