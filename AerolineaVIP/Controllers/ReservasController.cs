//********************************************
// Pantallas 8 a 14 y 16: Flujo Completo de Reservas, Pago Simulado, Cancelación y Comprobantes
// (100% asíncrono, MongoDB + SQL Server Identity, sin ViewModels)
//********************************************
using System.Text.Json;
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
    public class ReservasController : Controller
    {
        private readonly AerolineaMongoContext _context;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly ILogger<ReservasController> _logger;

        private const string SessionVueloId = "Reserva_VueloId";
        private const string SessionAsientos = "Reserva_Asientos";
        private const string SessionPasajerosJson = "Reserva_PasajerosJson";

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
                var codigos = (asientosSeleccionados ?? "")
                    .Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(c => c.Trim().ToUpperInvariant())
                    .Distinct()
                    .ToList();

                if (codigos.Count == 0 || codigos.Count > 7)
                {
                    TempData["Error"] = "Debe seleccionar entre 1 y 7 asientos disponibles.";
                    return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                }

                var asignaciones = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, vueloId));
                var ocupados = asignaciones.Select(a => Aeronave.MapearNumeroACodigo(a.numeroAsiento)).ToHashSet();

                if (asignaciones.Count + codigos.Count > 7)
                {
                    TempData["Error"] = "La solicitud supera la capacidad máxima de 7 asientos del Embraer Phenom 300E (RF-015 / RT-01).";
                    return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                }

                var conflicto = codigos.FirstOrDefault(c => ocupados.Contains(c) || Aeronave.MapearCodigoANumero(c) == 0);
                if (conflicto != null)
                {
                    TempData["Error"] = $"El asiento {conflicto} ya no está disponible o no es válido. Por favor seleccione otro.";
                    return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                }

                HttpContext.Session.SetString(SessionVueloId, vueloId);
                HttpContext.Session.SetString(SessionAsientos, string.Join(",", codigos));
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

                var listaPasajeros = new List<Pasajero>();
                var jsonPrevio = HttpContext.Session.GetString(SessionPasajerosJson);
                if (!string.IsNullOrEmpty(jsonPrevio))
                {
                    var deserializados = JsonSerializer.Deserialize<List<Pasajero>>(jsonPrevio);
                    if (deserializados != null && deserializados.Count == asientos.Count)
                    {
                        listaPasajeros = deserializados;
                    }
                }

                while (listaPasajeros.Count < asientos.Count)
                {
                    listaPasajeros.Add(new Pasajero { tipoDocumentoCodigo = "CEDULA" });
                }

                ViewBag.Vuelo = vuelo;
                ViewBag.Asientos = asientos;
                ViewBag.TiposDocumento = tiposDoc;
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
            ViewBag.TiposDocumento = tiposDoc;

            try
            {
                if (pasajeros == null || pasajeros.Count != asientos.Count)
                {
                    ModelState.AddModelError("", "Debe completar los datos de todos los pasajeros seleccionados.");
                    return View(pasajeros ?? new List<Pasajero>());
                }

                var documentosUnicos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < pasajeros.Count; i++)
                {
                    var p = pasajeros[i];
                    var error = p.ValidarReglasNegocio();
                    if (error != null)
                    {
                        ModelState.AddModelError("", $"Pasajero {i + 1} (Asiento {asientos[i]}): {error}");
                        continue;
                    }

                    var claveDoc = $"{p.tipoDocumentoCodigo}:{p.numeroDocumento}";
                    if (!documentosUnicos.Add(claveDoc))
                    {
                        ModelState.AddModelError("", $"El documento {p.numeroDocumento} está duplicado en esta misma reserva (RF-017).");
                    }
                }

                if (!ModelState.IsValid)
                {
                    return View(pasajeros);
                }

                HttpContext.Session.SetString(SessionPasajerosJson, JsonSerializer.Serialize(pasajeros));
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
            var pasajerosJson = HttpContext.Session.GetString(SessionPasajerosJson);

            if (string.IsNullOrEmpty(vueloId) || string.IsNullOrEmpty(asientosStr) || string.IsNullOrEmpty(pasajerosJson))
                return RedirectToAction("Buscar", "Vuelos");

            try
            {
                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo == null) return RedirectToAction("Buscar", "Vuelos");

                var pasajeros = JsonSerializer.Deserialize<List<Pasajero>>(pasajerosJson) ?? new List<Pasajero>();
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
            var pasajerosJson = HttpContext.Session.GetString(SessionPasajerosJson);

            if (string.IsNullOrEmpty(vueloId) || string.IsNullOrEmpty(asientosStr) || string.IsNullOrEmpty(pasajerosJson))
                return RedirectToAction("Buscar", "Vuelos");

            if (!aceptaCondiciones)
            {
                TempData["Error"] = "Debe aceptar las condiciones de reserva y retención de 20 minutos (DP-07).";
                return RedirectToAction(nameof(Confirmar));
            }

            try
            {
                var usuario = await _userManager.GetUserAsync(User);
                if (usuario == null) return Challenge();

                var vuelo = await _context.Vuelos.Find(v => v._id == vueloId).FirstOrDefaultAsync();
                if (vuelo == null) return NotFound();

                var asientos = asientosStr.Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
                var pasajerosForm = JsonSerializer.Deserialize<List<Pasajero>>(pasajerosJson) ?? new List<Pasajero>();

                // Revalidación final en servidor contra MongoDB (RF-015 / RF-022 / DP-07)
                var asignacionesActuales = await _context.ObtenerAsignacionesQueOcupanAsync(
                    Builders<Asignacion>.Filter.Eq(a => a.vueloId, vueloId));

                if (asignacionesActuales.Count + asientos.Count > 7)
                {
                    TempData["Error"] = "La capacidad máxima de 7 asientos del vuelo ha sido alcanzada. Seleccione otro vuelo.";
                    return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                }

                var ocupados = asignacionesActuales.Select(a => a.numeroAsiento).ToHashSet();
                foreach (var cod in asientos)
                {
                    int num = Aeronave.MapearCodigoANumero(cod);
                    if (num == 0 || ocupados.Contains(num))
                    {
                        TempData["Error"] = $"El asiento {cod} acaba de ser ocupado por otra operación. Seleccione otro asiento.";
                        return RedirectToAction(nameof(SeleccionarAsientos), new { vueloId });
                    }
                }

                // 1. Crear o recuperar cada pasajero en colección pasajeros y verificar duplicado en el mismo vuelo (RF-017)
                var pasajerosIds = new List<string>();
                var ultimoPasajero = await _context.Pasajeros.Find(Builders<Pasajero>.Filter.Empty).SortByDescending(p => p.idSql).FirstOrDefaultAsync();
                int nextPasajeroSql = (ultimoPasajero?.idSql ?? 0) + 1;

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
                        // Verificar si ese pasajero ya tiene asiento activo en este mismo vuelo
                        bool yaEnVuelo = asignacionesActuales.Any(a => a.pasajeroId == existente._id);
                        if (yaEnVuelo)
                        {
                            TempData["Error"] = $"El pasajero {existente.NombreCompleto} ({existente.numeroDocumento}) ya tiene un asiento asignado en este vuelo (RF-017).";
                            return RedirectToAction(nameof(Pasajeros));
                        }
                        pasajerosIds.Add(existente._id);
                    }
                    else
                    {
                        var desc = tiposDoc.TryGetValue(tipoCod, out var cat) ? cat.descripcion : tipoCod;
                        var nuevoP = new Pasajero
                        {
                            _id = ObjectId.GenerateNewId().ToString(),
                            idSql = nextPasajeroSql++,
                            tipoDocumento = new TipoDocumentoEmb { codigo = tipoCod, descripcion = desc },
                            numeroDocumento = numDoc,
                            nombres = ValidadorEcuador.NormalizarNombrePropio(pForm.nombres),
                            apellidos = ValidadorEcuador.NormalizarNombrePropio(pForm.apellidos),
                            fechaNacimiento = pForm.fechaNacimiento.HasValue ? DateTime.SpecifyKind(pForm.fechaNacimiento.Value.Date, DateTimeKind.Utc) : null,
                            correo = string.IsNullOrWhiteSpace(pForm.correo) ? null : ValidadorEcuador.NormalizarEmail(pForm.correo),
                            telefono = string.IsNullOrWhiteSpace(pForm.telefono) ? null : ValidadorEcuador.NormalizarTelefono(pForm.telefono),
                            fechaRegistro = DateTime.UtcNow
                        };
                        await _context.Pasajeros.InsertOneAsync(nuevoP);
                        pasajerosIds.Add(nuevoP._id);
                    }
                }

                // 2. Insertar Reserva en estado PENDIENTE con expiración de 20 minutos (DP-07)
                var ultimaReserva = await _context.Reservas.Find(Builders<Reserva>.Filter.Empty).SortByDescending(r => r.idSql).FirstOrDefaultAsync();
                int nextReservaSql = (ultimaReserva?.idSql ?? 0) + 1;
                var ahoraUtc = DateTime.UtcNow;

                var reserva = new Reserva
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = nextReservaSql,
                    codigoReserva = Reserva.GenerarCodigoReserva(nextReservaSql),
                    usuarioId = usuario.Id,
                    fechaCreacion = ahoraUtc,
                    fechaExpiracion = ahoraUtc.AddMinutes(20),
                    estado = "PENDIENTE"
                };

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

                // Limpiar carrito temporal de sesión
                HttpContext.Session.Remove(SessionVueloId);
                HttpContext.Session.Remove(SessionAsientos);
                HttpContext.Session.Remove(SessionPasajerosJson);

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
                    TempData["Error"] = "La ventana de 20 minutos de esta reserva ha expirado y sus asientos fueron liberados (DP-07).";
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

                // Prevención de pago duplicado (RF-034 / RG-10)
                if (reserva.CompraAsociada?.estado == "PAGADA" || reserva.CompraAsociada?.PagoAprobado != null)
                {
                    TempData["Error"] = "Esta reserva ya cuenta con una compra pagada y aprobada (RF-034).";
                    return RedirectToAction(nameof(Exito), new { reservaId = reserva._id });
                }

                if (reserva.estado != "PENDIENTE" || reserva.EstaExpirada)
                {
                    if (reserva.EstaExpirada) await MarcarReservaExpiradaAsync(reserva);
                    TempData["Error"] = "La reserva ya no es elegible para pago (expirada o cancelada).";
                    return RedirectToAction(nameof(MisReservas));
                }

                var validacion = form.ValidarPagoSimulado();
                if (!validacion.Valido)
                {
                    ModelState.AddModelError("", validacion.Error!);
                    await CargarCatalogosPagoAsync();
                    return View(form);
                }

                var ahoraUtc = DateTime.UtcNow;
                var compraExistente = reserva.CompraAsociada;
                bool nuevaCompra = compraExistente == null;

                if (nuevaCompra)
                {
                    var ultimaCompra = await _context.Compras.Find(Builders<Compra>.Filter.Empty).SortByDescending(c => c.idSql).FirstOrDefaultAsync();
                    compraExistente = new Compra
                    {
                        _id = ObjectId.GenerateNewId().ToString(),
                        idSql = (ultimaCompra?.idSql ?? 0) + 1,
                        reservaId = reserva._id,
                        fechaCompra = ahoraUtc,
                        importe = reserva.TotalReserva,
                        moneda = "USD",
                        estado = "PENDIENTE",
                        claveIdempotencia = Guid.NewGuid().ToString(),
                        pagos = new List<PagoEmb>(),
                        comprobantes = new List<ComprobanteEmb>()
                    };
                }

                var todasCompras = await _context.Compras.Find(Builders<Compra>.Filter.Empty).ToListAsync();
                int nextPagoSql = todasCompras.SelectMany(c => c.pagos).Select(p => p.idSql).DefaultIfEmpty(0).Max() + 1;
                int intentoNum = compraExistente!.pagos.Count + 1;

                // Solo se persisten los últimos 4 dígitos — jamás PAN, CVV ni vencimiento (PCI-DSS DP-06)
                var pago = new PagoEmb
                {
                    idSql = nextPagoSql,
                    fechaPago = ahoraUtc,
                    importe = reserva.TotalReserva,
                    estado = validacion.EsRechazadoSimulado ? "RECHAZADO" : "APROBADO",
                    metodoPago = form.metodoPagoForm!,
                    marcaTarjeta = form.marcaTarjetaForm!,
                    ultimosCuatroDigitos = validacion.UltimosCuatro,
                    nombreTitular = ValidadorEcuador.NormalizarNombrePropio(form.nombreTitularForm).ToUpperInvariant(),
                    codigoOperacion = $"SIM-{reserva.codigoReserva}-{intentoNum:D2}",
                    esSimulado = true,
                    mensajeResultado = validacion.EsRechazadoSimulado
                        ? "Pago simulado rechazado (tarjeta terminada en 0000 según DP-06)."
                        : "Pago simulado aprobado satisfactoriamente."
                };

                compraExistente.pagos.Add(pago);

                if (validacion.EsRechazadoSimulado)
                {
                    compraExistente.estado = "PENDIENTE";
                    if (nuevaCompra)
                        await _context.Compras.InsertOneAsync(compraExistente);
                    else
                        await _context.Compras.ReplaceOneAsync(c => c._id == compraExistente._id, compraExistente);

                    ModelState.AddModelError("", "Pago simulado RECHAZADO (terminación 0000). La reserva permanece PENDIENTE; puede reintentar con otra tarjeta ficticia.");
                    await CargarCatalogosPagoAsync();
                    return View(form);
                }

                // Pago APROBADO: emitir comprobantes ACAD-xxxxxx y CNF-xxxxxx (DP-05)
                int nextCompSql = todasCompras.SelectMany(c => c.comprobantes).Select(c => c.idSql).DefaultIfEmpty(0).Max() + 1;
                compraExistente.estado = "PAGADA";
                compraExistente.comprobantes.Add(new ComprobanteEmb
                {
                    idSql = nextCompSql,
                    tipo = "CONFIRMACION",
                    numero = $"CNF-{nextCompSql:D6}",
                    fechaEmision = ahoraUtc,
                    estado = "EMITIDO"
                });
                compraExistente.comprobantes.Add(new ComprobanteEmb
                {
                    idSql = nextCompSql + 1,
                    tipo = "FACTURA",
                    numero = $"ACAD-{nextCompSql + 1:D6}",
                    fechaEmision = ahoraUtc,
                    estado = "EMITIDO"
                });

                if (nuevaCompra)
                    await _context.Compras.InsertOneAsync(compraExistente);
                else
                    await _context.Compras.ReplaceOneAsync(c => c._id == compraExistente._id, compraExistente);

                // Actualizar Reserva -> CONFIRMADA y Asignaciones -> CONFIRMADA (asientos Rojos)
                var updateReserva = Builders<Reserva>.Update
                    .Set(r => r.estado, "CONFIRMADA")
                    .Set(r => r.fechaExpiracion, null);
                await _context.Reservas.UpdateOneAsync(r => r._id == reserva._id, updateReserva);

                var updateAsig = Builders<Asignacion>.Update.Set(a => a.estado, "CONFIRMADA");
                await _context.Asignaciones.UpdateManyAsync(a => a.reservaId == reserva._id && a.estado == "PENDIENTE", updateAsig);

                TempData["Exito"] = $"Pago simulado APROBADO ({pago.codigoOperacion}). Tu reserva {reserva.codigoReserva} está CONFIRMADA.";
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
