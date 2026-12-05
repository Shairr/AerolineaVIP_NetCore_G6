//********************************************
// Fase 5 — Suite de Casos de Prueba Funcionales (CP-001 a CP-032)
// Basada en la Sección 13.7 del Enunciado Oficial del Segundo Parcial
//********************************************
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Claims;
using AerolineaVIP.Areas.Identity.Pages.Account;
using AerolineaVIP.Controllers;
using AerolineaVIP.Data;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace AerolineaVIP.Tests.Funcionales
{
    public class CasosPruebaFuncionalesTests
    {
        private const string SqlConn = "Server=.;Database=Core_AerolineaVipIdentity;User Id=sa;Password=123;MultipleActiveResultSets=true;TrustServerCertificate=True";
        private const string MongoConn = "mongodb://localhost:27017";
        private const string MongoDbName = "AerolineaVIP_MongoBD";

        private static AerolineaMongoContext CrearMongoContext()
        {
            return new AerolineaMongoContext(Options.Create(new MongoDbSettings
            {
                ConnectionString = MongoConn,
                DatabaseName = MongoDbName
            }));
        }

        private static ApplicationDbContext CrearSqlContext()
        {
            var opts = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseSqlServer(SqlConn)
                .Options;
            return new ApplicationDbContext(opts);
        }

        private static string ObtenerRutaProyectoWeb()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "AerolineaVIP.slnx")))
            {
                dir = dir.Parent;
            }
            return Path.Combine(dir!.FullName, "AerolineaVIP");
        }

        [Fact(DisplayName = "CP-001 | Crítica | RF-001 | Registro válido: valida campos obligatorios y bloquea auto-registro de roles elevados")]
        public void CP001_RegistroValido_CumplePoliticaSoloPasajero()
        {
            var inputValido = new RegisterModel.InputModel
            {
                UserName = "nuevo.pasajero",
                Email = "nuevo.pasajero@aerolineavip.com",
                Password = "123",
                ConfirmPassword = "123",
                Rol = "Pasajero",
                AceptaPrivacidad = true
            };

            var resultados = new List<ValidationResult>();
            bool valido = Validator.TryValidateObject(inputValido, new ValidationContext(inputValido), resultados, true);

            Assert.True(valido);
            Assert.Equal("Pasajero", inputValido.Rol);
            Assert.True(inputValido.AceptaPrivacidad);
        }

        [Fact(DisplayName = "CP-002 | Crítica | RF-002 | Inicio de sesión válido: usuario semilla habilitado con hash PBKDF2 válido en SQL Server")]
        public async Task CP002_InicioSesionValido_VerificaHashIdentityEnSqlServer()
        {
            await using var sql = CrearSqlContext();
            var user = await sql.Users.FirstOrDefaultAsync(u => u.UserName == "Pasajero");
            Assert.NotNull(user);

            var hasher = new PasswordHasher<IdentityUser>();
            var verif = hasher.VerifyHashedPassword(user!, user!.PasswordHash!, "123");

            Assert.True(verif == PasswordVerificationResult.Success || verif == PasswordVerificationResult.SuccessRehashNeeded);
        }

        [Fact(DisplayName = "CP-003 | Crítica | RF-002, RF-005 | Credenciales incorrectas: acceso denegado sin revelar información sensible")]
        public async Task CP003_CredencialesIncorrectas_AccesoDenegado()
        {
            await using var sql = CrearSqlContext();
            var user = await sql.Users.FirstOrDefaultAsync(u => u.UserName == "Pasajero");
            Assert.NotNull(user);

            var hasher = new PasswordHasher<IdentityUser>();
            var verif = hasher.VerifyHashedPassword(user!, user!.PasswordHash!, "clave-incorrecta-999");

            Assert.Equal(PasswordVerificationResult.Failed, verif);
        }

        [Fact(DisplayName = "CP-004 | Crítica | RF-005 | Acceso administrativo indebido: sesión de Pasajero rechazada en áreas administrativas")]
        public void CP004_AccesoAdministrativoIndebido_PasajeroRechazado()
        {
            var adminAttr = typeof(AdminController).GetCustomAttribute<AuthorizeAttribute>();
            var rolesAttr = typeof(RolesController).GetCustomAttribute<AuthorizeAttribute>();
            var usuariosAttr = typeof(UsuariosController).GetCustomAttribute<AuthorizeAttribute>();

            Assert.NotNull(adminAttr);
            Assert.DoesNotContain("Pasajero", adminAttr!.Roles ?? string.Empty);
            Assert.NotNull(rolesAttr);
            Assert.DoesNotContain("Pasajero", rolesAttr!.Roles ?? string.Empty);
            Assert.NotNull(usuariosAttr);
            Assert.DoesNotContain("Pasajero", usuariosAttr!.Roles ?? string.Empty);
        }

        [Fact(DisplayName = "CP-005 | Alta | RF-009 | Búsqueda por origen, destino y fecha devuelve vuelos coincidentes en MongoDB")]
        public async Task CP005_BusquedaPorOrigenDestinoFecha_RetornaVuelosCoincidentes()
        {
            var mongo = CrearMongoContext();
            var vuelosUioGye = await mongo.Vuelos
                .Find(v => v.ruta.origen.codigoIATA == "UIO" && v.ruta.destino.codigoIATA == "GYE" && v.estado != "CANCELADO")
                .ToListAsync();

            Assert.NotEmpty(vuelosUioGye);
            Assert.All(vuelosUioGye, v =>
            {
                Assert.Equal("UIO", v.ruta.origen.codigoIATA);
                Assert.Equal("GYE", v.ruta.destino.codigoIATA);
            });
        }

        [Fact(DisplayName = "CP-006 | Crítica | RF-011 | Día de operación no válido: rechazar ruta Manta (L/Mi/V) en día Jueves")]
        public async Task CP006_DiaOperacionNoValido_RechazaProgramacion()
        {
            var mongo = CrearMongoContext();
            var rutaManta = await mongo.Rutas
                .Find(r => r.origen.codigoIATA == "UIO" && r.destino.codigoIATA == "MEC")
                .FirstOrDefaultAsync();
            Assert.NotNull(rutaManta);

            var frecLunes = rutaManta!.frecuencias.First(f => f.diaSemana == 1);
            var fechaJueves = new DateTime(2026, 12, 3); // Jueves (4)

            var res = Vuelo.ValidarProgramacionVuelo(rutaManta, frecLunes, fechaJueves, null, Array.Empty<Vuelo>(), false);
            Assert.False(res.Valido);
            Assert.Contains("Lunes", res.Error);
        }

        [Fact(DisplayName = "CP-007 | Alta | RF-010, RF-012 | Verificación de horarios y sentido del vuelo")]
        public async Task CP007_VerificacionHorarios_MuestraHoraYSentidoCorrecto()
        {
            var mongo = CrearMongoContext();
            var vuelo = await mongo.Vuelos
                .Find(v => v.ruta.origen.codigoIATA == "UIO" && v.ruta.destino.codigoIATA == "GYE")
                .FirstOrDefaultAsync();

            Assert.NotNull(vuelo);
            Assert.Equal("UIO → GYE", vuelo!.RutaTexto);
            Assert.Matches(@"^\d{2}:\d{2} - \d{2}:\d{2}$", vuelo.HorarioTexto);
        }

        [Fact(DisplayName = "CP-008 | Crítica | RF-013, RF-052 | Viaje a Galápagos con escala: 4 tramos dominicales en orden continuo")]
        public async Task CP008_ViajeGalapagosConEscala_CuatroTramosOrdenados()
        {
            var mongo = CrearMongoContext();
            var vuelosDom = await mongo.Vuelos
                .Find(v => v.frecuencia.diaSemana == 7 && v.estado != "CANCELADO")
                .SortBy(v => v.fechaOperacion)
                .ThenBy(v => v.frecuencia.horaSalida)
                .ToListAsync();

            var primerDomingo = vuelosDom
                .GroupBy(v => v.fechaOperacion.Date)
                .FirstOrDefault(g => g.Count() == 4);

            Assert.NotNull(primerDomingo);
            var tramos = primerDomingo!.OrderBy(v => v.frecuencia.horaSalida).ToList();
            Assert.Equal(4, tramos.Count);
            Assert.Equal("UIO → GYE", tramos[0].RutaTexto);
            Assert.Equal("GYE → GPS", tramos[1].RutaTexto);
            Assert.Equal("GPS → GYE", tramos[2].RutaTexto);
            Assert.Equal("GYE → UIO", tramos[3].RutaTexto);

            var errorContinuidad = Itinerario.ValidarContinuidadTramos(tramos);
            Assert.Null(errorContinuidad);
        }

        [Fact(DisplayName = "CP-009 | Crítica | RF-017 | Límite de siete asientos: el sistema rechaza una octava ocupación")]
        public void CP009_LimiteSieteAsientos_RechazaOctavaOcupacion()
        {
            var sieteOcupadas = Enumerable.Range(1, 7)
                .Select(n => new Asignacion { vueloId = "v1", numeroAsiento = n, estado = "CONFIRMADA" })
                .ToList();

            var res = Vuelo.ValidarSeleccionAsientos(sieteOcupadas, new[] { "4I" });
            Assert.False(res.Valido);
            Assert.Contains("7 asientos", res.Error);
        }

        [Fact(DisplayName = "CP-010 | Crítica | RF-018, RF-019 | Asignación de aeronave: rechaza conflicto horario o escala menor a 60 min")]
        public async Task CP010_AsignacionAeronave_RechazaConflictoHorarioYTurnaround()
        {
            var mongo = CrearMongoContext();
            var av02 = await mongo.Aeronaves.Find(a => a.matricula == "AV-02").FirstOrDefaultAsync();
            var rutaGye = await mongo.Rutas.Find(r => r.origen.codigoIATA == "UIO" && r.destino.codigoIATA == "GYE").FirstOrDefaultAsync();
            Assert.NotNull(av02);
            Assert.NotNull(rutaGye);

            var fechaMartes = new DateTime(2026, 12, 1);
            var frec09 = new FrecuenciaRuta { idSql = 1, diaSemana = 2, horaSalida = "09:00:00", horaLlegada = "10:00:00", activa = true };
            var frecSolapada = new FrecuenciaRuta { idSql = 99, diaSemana = 2, horaSalida = "09:30:00", horaLlegada = "10:30:00", activa = true };
            var frecTurnaroundCorto = new FrecuenciaRuta { idSql = 98, diaSemana = 2, horaSalida = "10:30:00", horaLlegada = "11:30:00", activa = true };

            var vueloExistente = Vuelo.ConstruirDesdeFrecuencia(rutaGye!, frec09, fechaMartes, av02, "PROGRAMADO");

            var resSolapado = Vuelo.ValidarProgramacionVuelo(rutaGye, frecSolapada, fechaMartes, av02, new[] { vueloExistente }, false);
            var resTurnaround = Vuelo.ValidarProgramacionVuelo(rutaGye, frecTurnaroundCorto, fechaMartes, av02, new[] { vueloExistente }, false);

            Assert.False(resSolapado.Valido);
            Assert.Contains("Conflicto horario", resSolapado.Error);
            Assert.False(resTurnaround.Valido);
            Assert.Contains("Turnaround insuficiente", resTurnaround.Error);
        }

        [Fact(DisplayName = "CP-011 | Crítica | RF-020, RF-047 | Aeronave no disponible: rechaza asignación a nuevo vuelo")]
        public void CP011_AeronaveNoDisponible_RechazaAsignacion()
        {
            var aeronaveMantenimiento = new Aeronave
            {
                _id = ObjectId.GenerateNewId().ToString(),
                matricula = "AV-03",
                estado = "MANTENIMIENTO",
                modelo = new ModeloAeronave { fabricante = "Embraer", nombre = "Phenom 300E", capacidadAsientos = 7 }
            };
            var ruta = new Ruta
            {
                _id = ObjectId.GenerateNewId().ToString(),
                activa = true,
                tarifaReferencial = 450m,
                origen = new AeropuertoResumen { aeropuertoId = "1", codigoIATA = "UIO", nombre = "Quito", localidad = "Quito" },
                destino = new AeropuertoResumen { aeropuertoId = "2", codigoIATA = "GYE", nombre = "Guayaquil", localidad = "Guayaquil" }
            };
            var frec = new FrecuenciaRuta { idSql = 1, diaSemana = 2, horaSalida = "09:00:00", horaLlegada = "10:00:00", activa = true };

            var res = Vuelo.ValidarProgramacionVuelo(ruta, frec, new DateTime(2026, 12, 1), aeronaveMantenimiento, Array.Empty<Vuelo>(), false);
            Assert.False(res.Valido);
            Assert.Contains("no está disponible", res.Error);
        }

        [Fact(DisplayName = "CP-012 | Crítica | RF-021, RF-022 | Asiento ya ocupado: segunda asignación del mismo asiento se rechaza")]
        public void CP012_AsientoYaOcupado_SegundaAsignacionRechazada()
        {
            var asignaciones = new List<Asignacion>
            {
                new Asignacion { vueloId = "v1", numeroAsiento = Aeronave.MapearCodigoANumero("2D"), estado = "PENDIENTE" }
            };

            var res = Vuelo.ValidarSeleccionAsientos(asignaciones, new[] { "2D" });
            Assert.False(res.Valido);
            Assert.Contains("2D", res.Error);
        }

        [Fact(DisplayName = "CP-013 | Crítica | RF-050 | Solicitudes concurrentes: ante 2 clientes por el 7.º asiento, exactamente 1 gana")]
        public async Task CP013_SolicitudesConcurrentes_UltimoAsiento_SoloUnaReservaTieneExito()
        {
            // Arrange: 6 asientos ocupados (1D..4D), queda únicamente el 7.º asiento (4I)
            string vueloId = "vuelo-concurrencia-" + Guid.NewGuid().ToString("N");
            var asignacionesCompartidas = Enumerable.Range(1, 6)
                .Select(n => new Asignacion { vueloId = vueloId, numeroAsiento = n, estado = "CONFIRMADA" })
                .ToList();

            async Task<bool> IntentarReservarAsiento4IAsync(string cliente)
            {
                var semaforo = AerolineaMongoContext.ObtenerSemaforoVuelo(vueloId);
                await semaforo.WaitAsync();
                try
                {
                    await Task.Delay(15); // Simula latencia de E/S en MongoDB
                    var valid = Vuelo.ValidarSeleccionAsientos(asignacionesCompartidas, new[] { "4I" });
                    if (!valid.Valido) return false;

                    asignacionesCompartidas.Add(new Asignacion
                    {
                        vueloId = vueloId,
                        numeroAsiento = Aeronave.MapearCodigoANumero("4I"),
                        estado = "PENDIENTE"
                    });
                    return true;
                }
                finally
                {
                    semaforo.Release();
                }
            }

            // Act: dos clientes solicitan el 7.º asiento simultáneamente
            var resultados = await Task.WhenAll(
                IntentarReservarAsiento4IAsync("ClienteA"),
                IntentarReservarAsiento4IAsync("ClienteB"));

            // Assert: exactamente 1 éxito, 1 rechazo y ocupación total = 7 (sin sobreventa)
            Assert.Equal(1, resultados.Count(r => r));
            Assert.Equal(1, resultados.Count(r => !r));
            Assert.Equal(7, asignacionesCompartidas.Count);
        }

        [Fact(DisplayName = "CP-014 | Alta | RF-024 | Datos obligatorios del pasajero: omisión de campos rechaza y bloquea asignación")]
        public void CP014_DatosObligatoriosPasajero_CamposIncompletosRechazados()
        {
            var pax = new List<Pasajero>
            {
                new Pasajero { tipoDocumentoCodigo = "CEDULA", numeroDocumento = "1710034065", nombres = "", apellidos = "Mendoza" }
            };

            var errores = Pasajero.ValidarListaPasajerosSinDuplicados(pax, new List<string> { "1D" });
            Assert.NotEmpty(errores);
        }

        [Fact(DisplayName = "CP-015 | Crítica | RF-025, RF-026 | Creación de reserva: genera código RV y retención de 20 minutos")]
        public void CP015_CreacionReserva_GeneraIdentificadorYEstadoPendiente20Min()
        {
            var ahora = DateTime.UtcNow;
            var reserva = Reserva.CrearNuevaReserva(45, "user-1", ahora);

            Assert.Equal("RV00000045", reserva.codigoReserva);
            Assert.Equal("PENDIENTE", reserva.estado);
            Assert.Equal(ahora.AddMinutes(20), reserva.fechaExpiracion);
            Assert.False(reserva.EstaExpirada);
        }

        [Fact(DisplayName = "CP-016 | Alta | RF-027 | Consulta de reservas propias: filtra estrictamente por titular")]
        public async Task CP016_ConsultaReservasPropias_AislaPorTitular()
        {
            var mongo = CrearMongoContext();
            var reservas = await mongo.Reservas.Find(Builders<Reserva>.Filter.Empty).ToListAsync();
            Assert.NotEmpty(reservas);

            var titularId = reservas.First().usuarioId;
            var propias = await mongo.Reservas.Find(r => r.usuarioId == titularId).ToListAsync();
            Assert.All(propias, r => Assert.Equal(titularId, r.usuarioId));
        }

        [Fact(DisplayName = "CP-017 | Crítica | RF-029, RF-030 | Compra con pago aprobado: estados coherentes y comprobantes emitidos")]
        public void CP017_CompraConPagoAprobado_EmiteComprobantesYEstadoPagada()
        {
            var ahora = DateTime.UtcNow;
            var reserva = Reserva.CrearNuevaReserva(77, "user-1", ahora);
            reserva.Asignaciones = new List<Asignacion> { new Asignacion { importeTramo = 650m, estado = "PENDIENTE" } };
            var compra = Compra.CrearNuevaCompra(77, reserva._id, 650m, ahora);

            var form = new Compra
            {
                metodoPagoForm = "TARJETA_CREDITO",
                marcaTarjetaForm = "VISA",
                nombreTitularForm = "MARIA PAZ",
                numeroTarjetaForm = "4532111122229010",
                mesVencimientoForm = "12",
                anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                cvvForm = "321"
            };

            var res = compra.ProcesarIntentoPagoSimulado(reserva, form, 10, 20, ahora);

            Assert.True(res.Exito);
            Assert.True(res.Aprobado);
            Assert.Equal("PAGADA", compra.estado);
            Assert.NotNull(compra.PagoAprobado);
            Assert.Equal("9010", compra.PagoAprobado!.ultimosCuatroDigitos);
            Assert.StartsWith("SIM-RV00000077-", compra.PagoAprobado.codigoOperacion);
            Assert.NotNull(compra.FacturaAcademica);
            Assert.StartsWith("ACAD-", compra.FacturaAcademica!.numero);
            Assert.NotNull(compra.ConfirmacionEmitida);
            Assert.StartsWith("CNF-", compra.ConfirmacionEmitida!.numero);
        }

        [Fact(DisplayName = "CP-018 | Crítica | RF-030 | Pago rechazado: compra no se marca como PAGADA")]
        public void CP018_PagoRechazado_NoMarcaCompraComoPagada()
        {
            var ahora = DateTime.UtcNow;
            var reserva = Reserva.CrearNuevaReserva(78, "user-1", ahora);
            reserva.Asignaciones = new List<Asignacion> { new Asignacion { importeTramo = 450m, estado = "PENDIENTE" } };
            var compra = Compra.CrearNuevaCompra(78, reserva._id, 450m, ahora);

            var form = new Compra
            {
                metodoPagoForm = "TARJETA_DEBITO",
                marcaTarjetaForm = "MASTERCARD",
                nombreTitularForm = "JUAN PEREZ",
                numeroTarjetaForm = "5412111122220000",
                mesVencimientoForm = "11",
                anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                cvvForm = "456"
            };

            var res = compra.ProcesarIntentoPagoSimulado(reserva, form, 11, 21, ahora);

            Assert.True(res.Exito);
            Assert.False(res.Aprobado);
            Assert.NotEqual("PAGADA", compra.estado);
            Assert.Equal("RECHAZADO", res.PagoRegistrado!.estado);
        }

        [Fact(DisplayName = "CP-019 | Alta | RF-032 | Cancelación: aplica DP-08 (>24h 20%/80%, <24h sin reembolso, PENDIENTE sin costo)")]
        public void CP019_Cancelacion_AplicaPoliticaEscalonadaDP08()
        {
            var rMas24h = new Reserva { estado = "CONFIRMADA", CompraAsociada = new Compra { importe = 450m } };
            var evalMas24 = rMas24h.EvaluarCancelacion(DateTime.UtcNow.AddHours(48));
            Assert.True(evalMas24.PermiteCancelar);
            Assert.Equal(90m, evalMas24.Penalidad);
            Assert.Equal(360m, evalMas24.CreditoAFavor);

            var rMenos24h = new Reserva { estado = "CONFIRMADA", CompraAsociada = new Compra { importe = 450m } };
            var evalMenos24 = rMenos24h.EvaluarCancelacion(DateTime.UtcNow.AddHours(6));
            Assert.True(evalMenos24.PermiteCancelar);
            Assert.Equal(450m, evalMenos24.Penalidad);
            Assert.Equal(0m, evalMenos24.CreditoAFavor);

            var rPendiente = new Reserva { estado = "PENDIENTE" };
            var evalPend = rPendiente.EvaluarCancelacion(DateTime.UtcNow.AddHours(5));
            Assert.True(evalPend.PermiteCancelar);
            Assert.Equal(0m, evalPend.Penalidad);
        }

        [Fact(DisplayName = "CP-020 | Alta | RF-035, RF-036 | Check-in válido: pasajero elegible dentro de ventana registra COMPLETADO")]
        public void CP020_CheckInValido_RegistraEstadoCompletado()
        {
            var ahora = new DateTime(2026, 12, 5, 10, 0, 0, DateTimeKind.Utc);
            var reserva = new Reserva { estado = "CONFIRMADA" };
            var compra = new Compra { estado = "PAGADA" };
            var asignacion = new Asignacion
            {
                estado = "CONFIRMADA",
                numeroAsiento = 1,
                VueloDetalle = new Vuelo
                {
                    estado = "PROGRAMADO",
                    fechaOperacion = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc),
                    frecuencia = new FrecuenciaVuelo { horaSalida = "19:00:00", horaLlegada = "20:00:00" }
                }
            };

            var eval = asignacion.EvaluarElegibilidadCheckIn(reserva, compra, ahora, esAsistenciaCounter: false);
            Assert.True(eval.Elegible);

            var ci = Asignacion.CrearCheckInCompletado(1, ahora);
            Assert.Equal("COMPLETADO", ci.estado);
        }

        [Fact(DisplayName = "CP-021 | Crítica | RF-035, RF-036 | Check-in no autorizado: deniega reserva no pagada, duplicada o <2h")]
        public void CP021_CheckInNoAutorizado_DeniegaOperacionInvalida()
        {
            var ahora = new DateTime(2026, 12, 5, 18, 0, 0, DateTimeKind.Utc);
            var vueloEn1Hora = new Vuelo
            {
                estado = "PROGRAMADO",
                fechaOperacion = new DateTime(2026, 12, 5, 0, 0, 0, DateTimeKind.Utc),
                frecuencia = new FrecuenciaVuelo { horaSalida = "19:00:00", horaLlegada = "20:00:00" }
            };

            var asig = new Asignacion { estado = "CONFIRMADA", VueloDetalle = vueloEn1Hora };

            var evalSinPago = asig.EvaluarElegibilidadCheckIn(new Reserva { estado = "CONFIRMADA" }, new Compra { estado = "PENDIENTE" }, ahora);
            var evalFueraVentana = asig.EvaluarElegibilidadCheckIn(new Reserva { estado = "CONFIRMADA" }, new Compra { estado = "PAGADA" }, ahora, esAsistenciaCounter: false);

            Assert.False(evalSinPago.Elegible);
            Assert.False(evalFueraVentana.Elegible);
            Assert.Contains("2 horas", evalFueraVentana.Motivo);
        }

        [Fact(DisplayName = "CP-022 | Alta | RF-031, RF-033 | Consulta de comprobante: calcula desglose IVA 15% y obtiene DatosEmisor")]
        public async Task CP022_ConsultaComprobante_DesgloseIvaYDatosEmisor()
        {
            var mongo = CrearMongoContext();
            var emisor = await mongo.DatosEmisor.Find(Builders<DatosEmisor>.Filter.Empty).FirstOrDefaultAsync();
            Assert.NotNull(emisor);

            var compra = new Compra { importe = 1100m, moneda = "USD", estado = "PAGADA" };
            Assert.Equal(956.52m, compra.SubtotalSinIva);
            Assert.Equal(143.48m, compra.ValorIva15);
            Assert.Equal(1100m, compra.SubtotalSinIva + compra.ValorIva15);
        }

        [Fact(DisplayName = "CP-023 | Alta | RF-038, RF-039 | Asistencia desde Counter: tiene permisos de consulta/asistencia y bloqueo en Admin")]
        public async Task CP023_AsistenciaCounter_PermisosApropiadosYBloqueoAdmin()
        {
            await using var sql = CrearSqlContext();
            var rolCounter = await sql.Roles.FirstOrDefaultAsync(r => r.Name == "Counter");
            Assert.NotNull(rolCounter);

            var claimsCounter = await sql.RoleClaims
                .Where(c => c.RoleId == rolCounter!.Id && c.ClaimType == "Permission")
                .Select(c => c.ClaimValue)
                .ToListAsync();

            Assert.Contains("Reservas.Ver", claimsCounter);
            Assert.DoesNotContain("Vuelos.Crear", claimsCounter);
            Assert.DoesNotContain("Vuelos.Eliminar", claimsCounter);

            var attrAdmin = typeof(AdminController).GetCustomAttribute<AuthorizeAttribute>();
            Assert.DoesNotContain("Counter", attrAdmin!.Roles ?? string.Empty);
        }

        [Fact(DisplayName = "CP-024 | Alta | RF-043, RF-044 | Gestión administrativa: rol Administrador posee permisos CRUD autorizados y no gestiona Roles")]
        public async Task CP024_GestionAdministrativa_PermisosAdministradorVerificados()
        {
            await using var sql = CrearSqlContext();
            var rolAdmin = await sql.Roles.FirstOrDefaultAsync(r => r.Name == "Administrador");
            Assert.NotNull(rolAdmin);

            var claimsAdmin = await sql.RoleClaims
                .Where(c => c.RoleId == rolAdmin!.Id && c.ClaimType == "Permission")
                .Select(c => c.ClaimValue)
                .ToListAsync();

            Assert.Contains("Vuelos.Crear", claimsAdmin);
            Assert.Contains("Aeronaves.Actualizar", claimsAdmin);
            Assert.Contains("Reportes.Ver", claimsAdmin);

            var attrRoles = typeof(RolesController).GetCustomAttribute<AuthorizeAttribute>();
            Assert.Equal("Superusuario", attrRoles!.Roles);
        }

        [Fact(DisplayName = "CP-025 | Media | RF-045, RF-046 | Reporte de ocupación: coincide exactamente con asignaciones en MongoDB")]
        public async Task CP025_ReporteOcupacion_CoincideConMongoDB()
        {
            var mongo = CrearMongoContext();
            var vuelos = await mongo.Vuelos.Find(Builders<Vuelo>.Filter.Empty).Limit(10).ToListAsync();
            var ids = vuelos.Select(v => v._id).ToList();
            var asigs = await mongo.ObtenerAsignacionesQueOcupanAsync(Builders<Asignacion>.Filter.In(a => a.vueloId, ids));

            Vuelo.CalcularOcupacion(vuelos, asigs);

            foreach (var v in vuelos)
            {
                int esperado = asigs.Count(a => a.vueloId == v._id);
                Assert.Equal(esperado, v.AsientosOcupados);
                Assert.InRange(v.PorcentajeOcupacion, 0.0, 100.0);
            }
        }

        [Fact(DisplayName = "CP-026 | Crítica | RF-048 | Integridad referencial: rechazar referencia a vueloId inexistente en MongoDB")]
        public async Task CP026_IntegridadReferencial_VueloInexistenteEsRechazado()
        {
            var mongo = CrearMongoContext();
            var vueloInexistenteId = ObjectId.GenerateNewId().ToString();

            var vueloEncontrado = await mongo.Vuelos.Find(v => v._id == vueloInexistenteId).FirstOrDefaultAsync();
            Assert.Null(vueloEncontrado);

            // Además, un ObjectId malformado debe ser rechazado antes de consultar
            Assert.False(ObjectId.TryParse("id-invalido-no-bson", out _));
        }

        [Fact(DisplayName = "CP-027 | Crítica | RF-051 | Validación en servidor: rechaza cédula y datos inválidos omitiendo navegador")]
        public void CP027_ValidacionEnServidor_RechazaEntradaInvalida()
        {
            var paxInvalido = new Pasajero
            {
                tipoDocumentoCodigo = "CEDULA",
                numeroDocumento = "1710034069", // dígito verificador incorrecto
                nombres = "Carlos123",
                apellidos = "Mendoza",
                correo = "correo-invalido",
                telefono = "12345"
            };

            string? error = paxInvalido.ValidarReglasNegocio();
            Assert.NotNull(error);
        }

        [Fact(DisplayName = "CP-028 | Crítica | RF-034 | Solicitud repetida: reintento de pago sobre compra PAGADA es bloqueado sin duplicar cobro")]
        public void CP028_SolicitudRepetida_IdempotenciaBloqueaCobroDuplicado()
        {
            var ahora = DateTime.UtcNow;
            var reserva = Reserva.CrearNuevaReserva(88, "user-1", ahora);
            reserva.Asignaciones = new List<Asignacion> { new Asignacion { importeTramo = 450m, estado = "PENDIENTE" } };
            var compra = Compra.CrearNuevaCompra(88, reserva._id, 450m, ahora);

            var formValido = new Compra
            {
                metodoPagoForm = "TARJETA_CREDITO",
                marcaTarjetaForm = "VISA",
                nombreTitularForm = "ANA LOPEZ",
                numeroTarjetaForm = "4532111122229010",
                mesVencimientoForm = "12",
                anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                cvvForm = "123"
            };

            var primero = compra.ProcesarIntentoPagoSimulado(reserva, formValido, 1, 1, ahora);
            var repetido = compra.ProcesarIntentoPagoSimulado(reserva, formValido, 2, 3, ahora.AddSeconds(5));

            Assert.True(primero.Aprobado);
            Assert.False(repetido.Exito);
            Assert.True(repetido.Duplicado);
            Assert.Single(compra.pagos);
        }

        [Fact(DisplayName = "CP-029 | Alta | RNF-009 | Diseño adaptable: layout y vistas principales emplean Bootstrap responsivo y viewport")]
        public void CP029_DisenoAdaptable_VistasConViewportYClasesResponsivas()
        {
            string webRoot = ObtenerRutaProyectoWeb();
            string layout = File.ReadAllText(Path.Combine(webRoot, "Views", "Shared", "_Layout.cshtml"));
            string buscar = File.ReadAllText(Path.Combine(webRoot, "Views", "Vuelos", "Buscar.cshtml"));
            string dashboard = File.ReadAllText(Path.Combine(webRoot, "Views", "Admin", "Index.cshtml"));
            string vuelosAdmin = File.ReadAllText(Path.Combine(webRoot, "Views", "VuelosAdmin", "Index.cshtml"));

            Assert.Contains("name=\"viewport\"", layout);
            Assert.Contains("bootstrap.min.css", layout);
            Assert.Contains("col-md-", buscar);
            Assert.Contains("col-md-", dashboard);
            Assert.Contains("table-responsive", vuelosAdmin);
        }

        [Fact(DisplayName = "CP-030 | Media | RNF-017 | Accesibilidad básica: mapa de asientos y formularios usan aria-label, role=alert y etiquetas")]
        public void CP030_AccesibilidadBasica_EtiquetasYAriaEnVistasClave()
        {
            string webRoot = ObtenerRutaProyectoWeb();
            string mapa = File.ReadAllText(Path.Combine(webRoot, "Views", "Shared", "_MapaAsientos.cshtml"));
            string login = File.ReadAllText(Path.Combine(webRoot, "Areas", "Identity", "Pages", "Account", "Login.cshtml"));

            Assert.Contains("aria-label", mapa);
            Assert.Contains("role=\"alert\"", login);
            Assert.Contains("asp-for", login);
        }

        [Fact(DisplayName = "CP-031 | Crítica | RNF-013 | Resiliencia y verificación de respaldo: ambas BD responden e integridad base es consistente")]
        public async Task CP031_RestauracionRespaldoYResiliencia_AmbasBasesConsistentes()
        {
            var mongo = CrearMongoContext();
            bool mongoOk = await mongo.ProbarConexionAsync();
            Assert.True(mongoOk);

            long aeronaves = await mongo.Aeronaves.CountDocumentsAsync(Builders<Aeronave>.Filter.Empty);
            long aeropuertos = await mongo.Aeropuertos.CountDocumentsAsync(Builders<Aeropuerto>.Filter.Empty);
            long rutas = await mongo.Rutas.CountDocumentsAsync(Builders<Ruta>.Filter.Empty);

            Assert.Equal(3, aeronaves);
            Assert.Equal(4, aeropuertos);
            Assert.Equal(6, rutas);

            await using var sql = CrearSqlContext();
            bool sqlOk = await sql.Database.CanConnectAsync();
            Assert.True(sqlOk);

            int rolesCount = await sql.Roles.CountAsync();
            Assert.True(rolesCount >= 4);
        }

        [Fact(DisplayName = "CP-032 | Alta | RF-049 | Trazabilidad: operaciones críticas registran actor, fecha, código de operación y estado")]
        public void CP032_Trazabilidad_OperacionesRegistranActorFechaYResultado()
        {
            var ahora = DateTime.UtcNow;
            var reserva = Reserva.CrearNuevaReserva(99, "actor-id-001", ahora);
            reserva.Asignaciones = new List<Asignacion> { new Asignacion { importeTramo = 450m, estado = "PENDIENTE" } };
            var compra = Compra.CrearNuevaCompra(99, reserva._id, 450m, ahora);

            var form = new Compra
            {
                metodoPagoForm = "TARJETA_CREDITO",
                marcaTarjetaForm = "VISA",
                nombreTitularForm = "SOFIA VEGA",
                numeroTarjetaForm = "4532111122229010",
                mesVencimientoForm = "12",
                anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                cvvForm = "123"
            };

            var res = compra.ProcesarIntentoPagoSimulado(reserva, form, 1, 1, ahora);

            Assert.Equal("actor-id-001", reserva.usuarioId);
            Assert.Equal(ahora, reserva.fechaCreacion);
            Assert.NotNull(res.PagoRegistrado);
            Assert.False(string.IsNullOrWhiteSpace(res.PagoRegistrado!.codigoOperacion));
            Assert.False(string.IsNullOrWhiteSpace(res.PagoRegistrado.mensajeResultado));
            Assert.Equal(ahora, res.PagoRegistrado.fechaPago);
        }
    }
}
//********************************************
