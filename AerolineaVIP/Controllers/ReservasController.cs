//********************************************
// Pantallas 8 a 14 y 16: Flujo Completo de Reservas, Pago Simulado, Cancelación y Comprobantes
// (100% asíncrono, MongoDB + SQL Server Identity, sin ViewModels, sin serialización JSON, lógica en Models)
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP.Controllers
{
    [Authorize]
    public class ReservasController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<ReservasController> _logger;

        private const string SessionVueloId = "Reserva_VueloId";
        private const string SessionAsientos = "Reserva_Asientos";

        public ReservasController(
            AerolineaMongoContext context,
            UserManager<IdentityUser> userManager,
            ILogger<ReservasController> logger)
        {
            _context = context;
            _userManager = userManager;
            _logger = logger;
        }

        // ============================================================
        // PANTALLA 8: SELECCIÓN DE VUELO Y ASIENTO (Paso 1)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> SeleccionarAsientos(string vueloId, int pasajeros = 1)
        {
            if (string.IsNullOrEmpty(vueloId) || !ObjectId.TryParse(vueloId, out _))
                return RedirectToAction("Buscar", "Vuelos");

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();

                if (vuelo.estado == "CANCELADO" || vuelo.estado == "COMPLETADO")
                {
                    TempData["Error"] = "Este vuelo no está habilitado para nuevas reservas.";
                    return RedirectToAction("Buscar", "Vuelos");
                }

                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, vueloId));

                Aeronave? aeronave = vuelo.aeronave != null
                    ? await _context.Aeronaves.Find(a => a._id == vuelo.aeronave.aeronaveId).FirstOrDefaultAsync()
                    : null;

                var previos = (HttpContext.Session.GetString(SessionAsientos) ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries);

                vuelo.CalcularAsientos(aeronave, asignaciones, previos);
                ViewBag.CantidadPasajeros = Math.Clamp(pasajeros, 1, Math.Max(1, vuelo.AsientosDisponibles ?? 1));
                ViewBag.AsientosPreseleccionados = HttpContext.Session.GetString(SessionAsientos) ?? "";

                return View(vuelo);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar selección de asientos para vuelo {VueloId}.", vueloId);
                TempData["Error"] = "No se pudo cargar el mapa de asientos.";
                return RedirectToAction("Buscar", "Vuelos");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SeleccionarAsientos(string vueloId, string asientosSeleccionados)
        {
            if (string.IsNullOrEmpty(vueloId) || !ObjectId.TryParse(vueloId, out _))
                return NotFound();

            try
            {
                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, vueloId));

                // Lógica de negocio delegada al Modelo (Vuelo_PARTIAL.cs)
                var codigosSolicitados = (asientosSeleccionados ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries);
                var validacion = Vuelo.ValidarSeleccionAsientos(asignaciones, codigosSolicitados);
                if (!validacion.Valido)
                {
                    TempData["Error"] = validacion.Error;
                    return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                }

                HttpContext.Session.SetString(SessionVueloId, vueloId);
                HttpContext.Session.SetString(SessionAsientos, string.Join(",", validacion.CodigosNormalizados));
                return RedirectToAction(nameof(Pasajeros));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al validar asientos seleccionados.");
                TempData["Error"] = "No se pudo procesar la selección de asientos.";
                return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
            }
        }

        // ============================================================
        // PANTALLA 9: REGISTRO DE DATOS DEL PASAJERO (Paso 2)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> Pasajeros()
        {
            var vueloId = HttpContext.Session.GetString(SessionVueloId);
            var asientosStr = HttpContext.Session.GetString(SessionAsientos);

            if (string.IsNullOrEmpty(vueloId) || string.IsNullOrEmpty(asientosStr))
            {
                TempData["Error"] = "Primero seleccione un vuelo y sus asientos.";
                return RedirectToAction("Buscar", "Vuelos");
            }

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo == null) return RedirectToAction("Buscar", "Vuelos");

                var asientos = asientosStr.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                var tiposDoc = await _context.Catalogos.Find(c => c.tipo == "TipoDocumentoIdentidad").ToListAsync();

                var previos = Pasajero.LeerDeSesion(HttpContext.Session);
                var listaPasajeros = previos.Count == asientos.Count ? previos : new List<Pasajero>();

                while (listaPasajeros.Count < asientos.Count)
                {
                    listaPasajeros.Add(new Pasajero { tipoDocumentoCodigo = "CEDULA" });
                }

                ViewBag.Vuelo = vuelo;
                ViewBag.Asientos = asientos;
                ViewBag.TiposDocumento = new SelectList(tiposDoc, "codigo", "descripcion");
                return View(listaPasajeros);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar pantalla de pasajeros.");
                TempData["Error"] = "No se pudo cargar el formulario de pasajeros.";
                return RedirectToAction("Buscar", "Vuelos");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Pasajeros(List<Pasajero> pasajeros)
        {
            var vueloId = HttpContext.Session.GetString(SessionVueloId);
            var asientosStr = HttpContext.Session.GetString(SessionAsientos);
            if (string.IsNullOrEmpty(vueloId) || string.IsNullOrEmpty(asientosStr))
                return RedirectToAction("Buscar", "Vuelos");

            var asientos = asientosStr.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
            var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
            var tiposDoc = await _context.Catalogos.Find(c => c.tipo == "TipoDocumentoIdentidad").ToListAsync();
            ViewBag.Vuelo = vuelo;
            ViewBag.Asientos = asientos;
            ViewBag.TiposDocumento = new SelectList(tiposDoc, "codigo", "descripcion");

            try
            {
                // Lógica de negocio delegada al Modelo (Pasajero_PARTIAL.cs)
                var errores = Pasajero.ValidarListaPasajerosSinDuplicados(pasajeros, asientos);
                foreach (var err in errores)
                {
                    ModelState.AddModelError("", err);
                }

                if (!ModelState.IsValid)
                {
                    return View(pasajeros ?? new List<Pasajero>());
                }

                Pasajero.GuardarEnSesion(HttpContext.Session, pasajeros!);
                return RedirectToAction(nameof(Confirmar));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al validar datos de pasajeros.");
                ModelState.AddModelError("", "Ocurrió un error al validar los pasajeros.");
                return View(pasajeros ?? new List<Pasajero>());
            }
        }

        // ============================================================
        // PANTALLA 10: CONFIRMACIÓN Y CREACIÓN DE RESERVA (Paso 3)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> Confirmar()
        {
            var vueloId = HttpContext.Session.GetString(SessionVueloId);
            var asientosStr = HttpContext.Session.GetString(SessionAsientos);
            var pasajeros = Pasajero.LeerDeSesion(HttpContext.Session);

            if (string.IsNullOrEmpty(vueloId) || string.IsNullOrEmpty(asientosStr) || pasajeros.Count == 0)
                return RedirectToAction("Buscar", "Vuelos");

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo == null) return RedirectToAction("Buscar", "Vuelos");

                var asientos = asientosStr.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

                ViewBag.Asientos = asientos;
                ViewBag.Pasajeros = pasajeros;
                ViewBag.TotalEstimado = vuelo.Precio * asientos.Count;
                return View(vuelo);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar resumen de confirmación.");
                TempData["Error"] = "No se pudo cargar el resumen de la reserva.";
                return RedirectToAction("Buscar", "Vuelos");
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmarReserva(bool aceptaCondiciones)
        {
            var vueloId = HttpContext.Session.GetString(SessionVueloId);
            var asientosStr = HttpContext.Session.GetString(SessionAsientos);
            var pasajerosForm = Pasajero.LeerDeSesion(HttpContext.Session);

            if (string.IsNullOrEmpty(vueloId) || string.IsNullOrEmpty(asientosStr) || pasajerosForm.Count == 0)
                return RedirectToAction("Buscar", "Vuelos");

            if (!aceptaCondiciones)
            {
                TempData["Error"] = "Debe aceptar las condiciones de reserva y el tiempo de retención de 20 minutos.";
                return RedirectToAction(nameof(Confirmar));
            }

            // Control de concurrencia asíncrono por vuelo para evitar sobreventa (RF-050 / CP-013)
            var semaforo = AerolineaMongoContext.ObtenerSemaforoVuelo(vueloId);
            await semaforo.WaitAsync();
            try
            {
                var usuario = await _userManager.GetUserAsync(User);
                if (usuario == null) return Challenge();

                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();

                var asientos = asientosStr.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();

                // Revalidación final en servidor delegada al Modelo (Vuelo_PARTIAL.cs — RF-015 / RF-022 / DP-07)
                var asignacionesActuales = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, vueloId));

                var validacionAsientos = Vuelo.ValidarSeleccionAsientos(asignacionesActuales, asientos);
                if (!validacionAsientos.Valido)
                {
                    TempData["Error"] = validacionAsientos.Error;
                    return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                }

                // 1. Crear o recuperar cada pasajero en colección pasajeros y verificar duplicado en el mismo vuelo (RF-017)
                var pasajerosIds = new List<string>();
                var ultimoPasajero = await _context.Pasajeros.Find(Builders<Pasajero>.Filter.Empty).SortByDescending(p => p.idSql).FirstOrDefaultAsync();
                int nextPasajeroSql = (ultimoPasajero?.idSql ?? 0) + 1;
                var ahoraUtc = DateTime.UtcNow;

                var tiposDoc = (await _context.Catalogos.Find(c => c.tipo == "TipoDocumentoIdentidad").ToListAsync())
                    .ToDictionary(c => c.codigo);

                foreach (var pForm in pasajerosForm)
                {
                    string tipoCod = (pForm.tipoDocumentoCodigo ?? "CEDULA").ToUpperInvariant();
                    string numDoc = ValidadorEcuador.NormalizarDocumento(pForm.numeroDocumento);

                    var existente = await _context.Pasajeros
                        .Find(p => p.tipoDocumento.codigo == tipoCod && p.numeroDocumento == numDoc)
                        .FirstOrDefaultAsync();

                    if (existente != null)
                    {
                        bool yaEnVuelo = asignacionesActuales.Any(a => a.pasajeroId == existente._id);
                        if (yaEnVuelo)
                        {
                            TempData["Error"] = $"El pasajero {existente.NombreCompleto} ({existente.numeroDocumento}) ya tiene un asiento asignado en este vuelo.";
                            return RedirectToAction(nameof(Pasajeros));
                        }
                        pasajerosIds.Add(existente._id);
                    }
                    else
                    {
                        var desc = tiposDoc.TryGetValue(tipoCod, out var cat) ? cat.descripcion : tipoCod;
                        var nuevoP = pForm.ConstruirEntidadParaInsercion(nextPasajeroSql++, desc, ahoraUtc);
                        await _context.Pasajeros.InsertOneAsync(nuevoP);
                        pasajerosIds.Add(nuevoP._id);
                    }
                }

                // 2. Insertar Reserva en estado PENDIENTE con expiración de 20 min delegada al Modelo (DP-07)
                var ultimaReserva = await _context.Reservas.Find(Builders<Reserva>.Filter.Empty).SortByDescending(r => r.idSql).FirstOrDefaultAsync();
                int nextReservaSql = (ultimaReserva?.idSql ?? 0) + 1;
                var reserva = Reserva.CrearNuevaReserva(nextReservaSql, usuario.Id, ahoraUtc);
                await _context.Reservas.InsertOneAsync(reserva);

                // 3. Insertar Asignaciones en estado PENDIENTE (asiento Morado)
                var ultimaAsig = await _context.Asignaciones.Find(Builders<Asignacion>.Filter.Empty).SortByDescending(a => a.idSql).FirstOrDefaultAsync();
                int nextAsigSql = (ultimaAsig?.idSql ?? 0) + 1;

                for (int i = 0; i < asientos.Count; i++)
                {
                    var asig = new Asignacion
                    {
                        _id = ObjectId.GenerateNewId().ToString(),
                        idSql = nextAsigSql++,
                        reservaId = reserva._id,
                        pasajeroId = pasajerosIds[i],
                        vueloId = vuelo._id,
                        numeroAsiento = Aeronave.MapearCodigoANumero(asientos[i]),
                        importeTramo = vuelo.Precio,
                        estado = "PENDIENTE",
                        fechaAsignacion = ahoraUtc,
                        checkIn = null
                    };
                    await _context.Asignaciones.InsertOneAsync(asig);
                }

                // Limpiar carrito temporal de sesión (sin JSON)
                HttpContext.Session.Remove(SessionVueloId);
                HttpContext.Session.Remove(SessionAsientos);
                Pasajero.LimpiarSesion(HttpContext.Session);

                TempData["Exito"] = $"Reserva {reserva.codigoReserva} creada en estado PENDIENTE (retención de 20 minutos). Complete el pago para confirmarla.";
                return RedirectToAction(nameof(Pagar), new { reservaId = reserva._id });
            }
            catch (MongoWriteException ex)
            {
                _logger.LogError(ex, "Error MongoDB al confirmar reserva.");
                TempData["Error"] = AerolineaMongoContext.TraducirErrorMongo(ex, "la reserva");
                return RedirectToAction(nameof(Confirmar));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error inesperado al confirmar reserva.");
                TempData["Error"] = "No se pudo registrar la reserva. Intente nuevamente.";
                return RedirectToAction(nameof(Confirmar));
            }
            finally
            {
                semaforo.Release();
            }
        }

        // ============================================================
        // PANTALLA 11: PROCESO DE COMPRA Y PAGO SIMULADO (Paso 4)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> Pagar(string reservaId)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var reserva = await CargarReservaCompletaAsync(reservaId);
                if (reserva == null) return NotFound();
                if (!await PuedeAccederReservaAsync(reserva)) return Forbid();

                if (reserva.estado == "CONFIRMADA" && reserva.CompraAsociada?.estado == "PAGADA")
                {
                    return RedirectToAction(nameof(Exito), new { reservaId = reserva._id });
                }

                if (reserva.EstaExpirada)
                {
                    await MarcarReservaExpiradaAsync(reserva);
                    TempData["Error"] = "El tiempo de retención de 20 minutos de esta reserva ha expirado y sus asientos fueron liberados.";
                    return RedirectToAction(nameof(MisReservas));
                }

                await CargarCatalogosPagoAsync();
                ViewBag.Reserva = reserva;

                var compraForm = new Compra
                {
                    reservaId = reserva._id,
                    importe = reserva.TotalReserva,
                    moneda = "USD",
                    metodoPagoForm = "TARJETA_CREDITO",
                    marcaTarjetaForm = "VISA"
                };

                return View(compraForm);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al abrir pantalla de pago para reserva {ReservaId}.", reservaId);
                TempData["Error"] = "No se pudo cargar el módulo de pago.";
                return RedirectToAction(nameof(MisReservas));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Pagar(string reservaId, [Bind("metodoPagoForm,marcaTarjetaForm,nombreTitularForm,numeroTarjetaForm,mesVencimientoForm,anioVencimientoForm,cvvForm")] Compra form)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var reserva = await CargarReservaCompletaAsync(reservaId);
                if (reserva == null) return NotFound();
                if (!await PuedeAccederReservaAsync(reserva)) return Forbid();

                ViewBag.Reserva = reserva;
                form.reservaId = reserva._id;
                form.importe = reserva.TotalReserva;

                var ahoraUtc = DateTime.UtcNow;

                // Elegibilidad y pago delegados al Modelo (Reserva_PARTIAL.cs y Compra_PARTIAL.cs)
                var elegibilidad = reserva.ValidarElegibilidadPago(ahoraUtc);
                if (!elegibilidad.PuedePagar)
                {
                    if (elegibilidad.Expirada) await MarcarReservaExpiradaAsync(reserva);
                    TempData["Error"] = elegibilidad.Error;
                    return RedirectToAction(elegibilidad.YaPagada ? nameof(Exito) : nameof(MisReservas),
                        elegibilidad.YaPagada ? new { reservaId = reserva._id } : null);
                }

                var compraExistente = reserva.CompraAsociada;
                bool nuevaCompra = compraExistente == null;

                if (nuevaCompra)
                {
                    var ultimaCompra = await _context.Compras.Find(Builders<Compra>.Filter.Empty).SortByDescending(c => c.idSql).FirstOrDefaultAsync();
                    compraExistente = Compra.CrearNuevaCompra((ultimaCompra?.idSql ?? 0) + 1, reserva._id, reserva.TotalReserva, ahoraUtc);
                }

                var todasCompras = await _context.Compras.Find(Builders<Compra>.Filter.Empty).ToListAsync();
                int nextPagoSql = todasCompras.SelectMany(c => c.pagos).Select(p => p.idSql).DefaultIfEmpty(0).Max() + 1;
                int nextCompSql = todasCompras.SelectMany(c => c.comprobantes).Select(c => c.idSql).DefaultIfEmpty(0).Max() + 1;

                var resultadoPago = compraExistente!.ProcesarIntentoPagoSimulado(reserva, form, nextPagoSql, nextCompSql, ahoraUtc);
                if (!resultadoPago.Exito)
                {
                    if (resultadoPago.Duplicado)
                    {
                        TempData["Error"] = resultadoPago.Error;
                        return RedirectToAction(nameof(Exito), new { reservaId = reserva._id });
                    }
                    ModelState.AddModelError("", resultadoPago.Error!);
                    await CargarCatalogosPagoAsync();
                    return View(form);
                }

                if (nuevaCompra)
                    await _context.Compras.InsertOneAsync(compraExistente);
                else
                    await _context.Compras.ReplaceOneAsync(c => c._id == compraExistente._id, compraExistente);

                if (!resultadoPago.Aprobado)
                {
                    ModelState.AddModelError("", resultadoPago.Error!);
                    await CargarCatalogosPagoAsync();
                    return View(form);
                }

                // Actualizar Reserva -> CONFIRMADA y Asignaciones -> CONFIRMADA (asientos Rojos)
                var updateReserva = Builders<Reserva>.Update
                    .Set(r => r.estado, "CONFIRMADA")
                    .Set(r => r.fechaExpiracion, null);
                await _context.Reservas.UpdateOneAsync(r => r._id == reserva._id, updateReserva);

                var updateAsig = Builders<Asignacion>.Update.Set(a => a.estado, "CONFIRMADA");
                await _context.Asignaciones.UpdateManyAsync(a => a.reservaId == reserva._id && a.estado == "PENDIENTE", updateAsig);

                TempData["Exito"] = $"Pago simulado APROBADO ({resultadoPago.PagoRegistrado!.codigoOperacion}). Tu reserva {reserva.codigoReserva} está CONFIRMADA.";
                return RedirectToAction(nameof(Exito), new { reservaId = reserva._id });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al procesar el pago simulado de la reserva {ReservaId}.", reservaId);
                ModelState.AddModelError("", "Ocurrió un error inesperado al procesar el pago. Intente nuevamente.");
                await CargarCatalogosPagoAsync();
                return View(form);
            }
        }

        // ============================================================
        // PANTALLA 12: CONFIRMACIÓN DE COMPRA O RESERVA
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> Exito(string reservaId)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var reserva = await CargarReservaCompletaAsync(reservaId);
                if (reserva == null) return NotFound();
                if (!await PuedeAccederReservaAsync(reserva)) return Forbid();
                return View(reserva);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al mostrar confirmación de reserva {ReservaId}.", reservaId);
                TempData["Error"] = "No se pudo mostrar el resumen de confirmación.";
                return RedirectToAction(nameof(MisReservas));
            }
        }

        // ============================================================
        // PANTALLA 13: CONSULTA DE RESERVAS (Cliente y Asistencia Counter)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> MisReservas(string? estadoFiltro, string? codigoBusqueda)
        {
            try
            {
                var usuario = await _userManager.GetUserAsync(User);
                if (usuario == null) return Challenge();

                bool esPersonalAutorizado = User.IsInRole("Superusuario") || User.IsInRole("Administrador") || User.IsInRole("Counter");
                var fb = Builders<Reserva>.Filter;
                var filtro = esPersonalAutorizado ? fb.Empty : fb.Eq(r => r.usuarioId, usuario.Id);

                if (!string.IsNullOrWhiteSpace(estadoFiltro))
                {
                    filtro &= fb.Eq(r => r.estado, estadoFiltro.Trim().ToUpperInvariant());
                }

                if (!string.IsNullOrWhiteSpace(codigoBusqueda))
                {
                    filtro &= fb.Regex(r => r.codigoReserva, new BsonRegularExpression(codigoBusqueda.Trim(), "i"));
                }

                var reservas = await _context.Reservas
                    .Find(filtro)
                    .SortByDescending(r => r.fechaCreacion)
                    .ToListAsync();

                await EnriquecerReservasAsync(reservas);

                ViewBag.EstadoFiltro = estadoFiltro;
                ViewBag.CodigoBusqueda = codigoBusqueda;
                ViewBag.EsPersonalAutorizado = esPersonalAutorizado;
                return View(reservas);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al consultar reservas.");
                TempData["Error"] = "No se pudo cargar el historial de reservas.";
                return View(new List<Reserva>());
            }
        }

        // ============================================================
        // PANTALLA 14: GESTIÓN DE RESERVAS Y CANCELACIONES (DP-08)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> Gestionar(string reservaId)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var reserva = await CargarReservaCompletaAsync(reservaId);
                if (reserva == null) return NotFound();
                if (!await PuedeAccederReservaAsync(reserva)) return Forbid();

                var eval = reserva.EvaluarCancelacion(reserva.VueloPrincipal?.FechaHoraSalidaUtc);
                ViewBag.PermiteCancelar = eval.PermiteCancelar;
                ViewBag.MensajePolitica = eval.MensajePolitica;
                ViewBag.Penalidad = eval.Penalidad;
                ViewBag.CreditoAFavor = eval.CreditoAFavor;
                return View(reserva);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cargar gestión de reserva {ReservaId}.", reservaId);
                TempData["Error"] = "No se pudo cargar la gestión de la reserva.";
                return RedirectToAction(nameof(MisReservas));
            }
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancelar(string reservaId, string? motivo)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var reserva = await CargarReservaCompletaAsync(reservaId);
                if (reserva == null) return NotFound();
                if (!await PuedeAccederReservaAsync(reserva)) return Forbid();

                var eval = reserva.EvaluarCancelacion(reserva.VueloPrincipal?.FechaHoraSalidaUtc);
                if (!eval.PermiteCancelar)
                {
                    TempData["Error"] = eval.MensajePolitica;
                    return RedirectToAction(nameof(Gestionar), new { reservaId });
                }

                // Transición autorizada: Reserva -> CANCELADA y Asignaciones -> CANCELADA (libera asientos a Verde)
                await _context.Reservas.UpdateOneAsync(
                    r => r._id == reserva._id,
                    Builders<Reserva>.Update.Set(r => r.estado, "CANCELADA"));

                await _context.Asignaciones.UpdateManyAsync(
                    a => a.reservaId == reserva._id && (a.estado == "PENDIENTE" || a.estado == "CONFIRMADA"),
                    Builders<Asignacion>.Update.Set(a => a.estado, "CANCELADA"));

                TempData["Exito"] = $"Reserva {reserva.codigoReserva} cancelada. Los asientos fueron liberados inmediatamente. ({eval.MensajePolitica})";
                return RedirectToAction(nameof(MisReservas));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al cancelar reserva {ReservaId}.", reservaId);
                TempData["Error"] = "No se pudo completar la cancelación.";
                return RedirectToAction(nameof(Gestionar), new { reservaId });
            }
        }

        // ============================================================
        // PANTALLA 16: COMPROBANTE ACADÉMICO DE COMPRA (DP-05 / RF-031..033)
        // ============================================================
        [HttpGet]
        public async Task<IActionResult> Comprobante(string reservaId)
        {
            if (string.IsNullOrEmpty(reservaId) || !ObjectId.TryParse(reservaId, out _))
                return NotFound();

            try
            {
                var reserva = await CargarReservaCompletaAsync(reservaId);
                if (reserva == null) return NotFound();

                // RF-033: Verificación estricta de titularidad del comprobante
                if (!await PuedeAccederReservaAsync(reserva)) return Forbid();

                if (reserva.CompraAsociada == null || reserva.CompraAsociada.estado != "PAGADA")
                {
                    TempData["Error"] = "El comprobante solo está disponible para reservas con compra pagada y aprobada.";
                    return RedirectToAction(nameof(Gestionar), new { reservaId });
                }

                var emisor = await _context.DatosEmisor.Find(Builders<DatosEmisor>.Filter.Empty).FirstOrDefaultAsync();
                ViewBag.DatosEmisor = emisor;
                return View(reserva);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al generar comprobante de reserva {ReservaId}.", reservaId);
                TempData["Error"] = "No se pudo visualizar el comprobante.";
                return RedirectToAction(nameof(MisReservas));
            }
        }

        private async Task<Reserva?> CargarReservaCompletaAsync(string reservaId)
        {
            var reserva = await _context.Reservas.Find(r => r._id == reservaId).FirstOrDefaultAsync();
            if (reserva == null) return null;
            await EnriquecerReservasAsync(new List<Reserva> { reserva });
            return reserva;
        }

        private async Task EnriquecerReservasAsync(List<Reserva> reservas)
        {
            if (reservas.Count == 0) return;

            var reservaIds = reservas.Select(r => r._id).ToList();
            var asignaciones = await _context.Asignaciones.Find(a => reservaIds.Contains(a.reservaId)).ToListAsync();
            var compras = await _context.Compras.Find(c => reservaIds.Contains(c.reservaId)).ToListAsync();

            var vueloIds = asignaciones.Select(a => a.vueloId).Distinct().ToList();
            var pasajeroIds = asignaciones.Select(a => a.pasajeroId).Distinct().ToList();

            var vuelos = vueloIds.Count > 0 ? await _context.Vuelos.Find(v => vueloIds.Contains(v._id)).ToListAsync() : new List<Vuelo>();
            var pasajeros = pasajeroIds.Count > 0 ? await _context.Pasajeros.Find(p => pasajeroIds.Contains(p._id)).ToListAsync() : new List<Pasajero>();

            var mapaVuelos = vuelos.ToDictionary(v => v._id);
            var mapaPasajeros = pasajeros.ToDictionary(p => p._id);
            var mapaCompras = compras.GroupBy(c => c.reservaId).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.fechaCompra).First());

            foreach (var a in asignaciones)
            {
                if (mapaVuelos.TryGetValue(a.vueloId, out var v)) a.VueloDetalle = v;
                if (mapaPasajeros.TryGetValue(a.pasajeroId, out var p)) a.PasajeroDetalle = p;
            }

            foreach (var r in reservas)
            {
                r.Asignaciones = asignaciones.Where(a => a.reservaId == r._id).OrderBy(a => a.numeroAsiento).ToList();
                r.VueloPrincipal = r.Asignaciones.FirstOrDefault()?.VueloDetalle;
                if (mapaCompras.TryGetValue(r._id, out var comp)) r.CompraAsociada = comp;
            }
        }

        private async Task<bool> PuedeAccederReservaAsync(Reserva reserva)
        {
            if (User.IsInRole("Superusuario") || User.IsInRole("Administrador") || User.IsInRole("Counter"))
                return true;

            var usuario = await _userManager.GetUserAsync(User);
            return usuario != null && string.Equals(reserva.usuarioId, usuario.Id, StringComparison.OrdinalIgnoreCase);
        }

        private async Task MarcarReservaExpiradaAsync(Reserva reserva)
        {
            await _context.Reservas.UpdateOneAsync(
                r => r._id == reserva._id && r.estado == "PENDIENTE",
                Builders<Reserva>.Update.Set(r => r.estado, "EXPIRADA"));
            await _context.Asignaciones.UpdateManyAsync(
                a => a.reservaId == reserva._id && a.estado == "PENDIENTE",
                Builders<Asignacion>.Update.Set(a => a.estado, "LIBERADA"));
            reserva.estado = "EXPIRADA";
        }

        private async Task CargarCatalogosPagoAsync()
        {
            ViewBag.MetodosPago = await _context.Catalogos.Find(c => c.tipo == "MetodoPago" && c.activo == true).ToListAsync();
            ViewBag.MarcasTarjeta = await _context.Catalogos.Find(c => c.tipo == "MarcaTarjeta" && c.activa == true).ToListAsync();
        }
    }
}
//********************************************
