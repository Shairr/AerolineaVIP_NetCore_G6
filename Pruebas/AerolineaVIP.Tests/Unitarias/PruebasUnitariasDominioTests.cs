//********************************************
// Fase 5 — Pruebas Unitarias Conceptuales (PU-01 a PU-08)
// Verificación aislada de reglas de negocio centralizadas en Models/*_PARTIAL.cs
//********************************************
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Security.Claims;
using AerolineaVIP.Controllers;
using AerolineaVIP.Models;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace AerolineaVIP.Tests.Unitarias
{
    public class PruebasUnitariasDominioTests
    {
        [Fact(DisplayName = "PU-01 | Capacidad de aeronave: rechazar ocupación superior a 7 asientos (RT-01 / RF-015)")]
        public void PU01_CapacidadAeronave_OcupacionSuperiorASiete_EsRechazada()
        {
            // Arrange: 7 asientos ocupados en Embraer Phenom 300E
            var ocupadas = Enumerable.Range(1, 7)
                .Select(n => new Asignacion { vueloId = "6a0006000000000000000001", numeroAsiento = n, estado = "CONFIRMADA" })
                .ToList();

            var aeronaveInvalida = new Aeronave { capacidadAsientosForm = 8 };

            // Act: intentar asignar una 8va plaza o configurar aeronave de 8 asientos
            var resultadoSeleccion = Vuelo.ValidarSeleccionAsientos(ocupadas, new[] { "1D" });
            var errorAeronave = aeronaveInvalida.ValidarCapacidadPhenom300E();

            // Assert
            Assert.False(resultadoSeleccion.Valido);
            Assert.Contains("7 asientos", resultadoSeleccion.Error);
            Assert.NotNull(errorAeronave);
            Assert.Contains("7 asientos", errorAeronave);
        }

        [Fact(DisplayName = "PU-02 | Validación de itinerario: fecha incompatible con día de operación (RT-02 / RF-011)")]
        public void PU02_ValidacionItinerario_FechaIncompatibleConDiaOperacion_EsRechazada()
        {
            // Arrange: frecuencia de Martes (diaSemana = 2), fecha de Miércoles 2026-12-02
            var ruta = CrearRutaPrueba("UIO", "GYE", 450m);
            var frecuenciaMartes = new FrecuenciaRuta { idSql = 1, diaSemana = 2, horaSalida = "09:00:00", horaLlegada = "10:00:00", activa = true };
            var fechaMiercoles = new DateTime(2026, 12, 2);

            // Act
            var validacion = Vuelo.ValidarProgramacionVuelo(ruta, frecuenciaMartes, fechaMiercoles, null, Array.Empty<Vuelo>(), false);

            // Assert
            Assert.False(validacion.Valido);
            Assert.Equal(nameof(Vuelo.fechaOperacion), validacion.Campo);
            Assert.Contains("Martes", validacion.Error);
        }

        [Fact(DisplayName = "PU-03 | Continuidad de tramos: destino distinto al origen siguiente es rechazado (DP-10 / RF-052)")]
        public void PU03_ContinuidadTramos_DestinoNoCoincideConOrigenSiguiente_EsRechazado()
        {
            // Arrange: Tramo 1 UIO -> GYE, Tramo 2 MEC -> GPS (discontinuo)
            var vuelo1 = CrearVueloPrueba("UIO", "GYE", new DateTime(2026, 12, 6), "09:00:00", "10:00:00");
            var vuelo2 = CrearVueloPrueba("MEC", "GPS", new DateTime(2026, 12, 6), "11:00:00", "13:00:00");

            // Act
            var errorContinuidad = Itinerario.ValidarContinuidadTramos(new List<Vuelo> { vuelo1, vuelo2 });

            // Assert
            Assert.NotNull(errorContinuidad);
            Assert.Contains("Continuidad inválida", errorContinuidad);
        }

        [Fact(DisplayName = "PU-04 | Validación de asiento: rechazar asiento inexistente 1I en Phenom 300E (DP-11)")]
        public void PU04_ValidacionAsiento_AsientoNoValido1I_EsRechazado()
        {
            // Arrange & Act: el espacio 1I corresponde a la puerta de abordaje
            bool esValido1I = Aeronave.EsCodigoAsientoValido("1I");
            bool esValido9Z = Aeronave.EsCodigoAsientoValido("9Z");
            var validacion = Vuelo.ValidarSeleccionAsientos(Array.Empty<Asignacion>(), new[] { "1I" });

            // Assert
            Assert.False(esValido1I);
            Assert.False(esValido9Z);
            Assert.False(validacion.Valido);
            Assert.Contains("1I", validacion.Error);
        }

        [Fact(DisplayName = "PU-05 | Estado de reserva: transición no permitida mantiene consistencia (RF-023 / DP-08)")]
        public void PU05_EstadoReserva_TransicionNoPermitida_PermaneceConsistente()
        {
            // Arrange: reserva CANCELADA intenta pasar a CONFIRMADA, y reserva CONFIRMADA con check-in intenta cancelar
            var reservaCancelada = new Reserva { estado = "CANCELADA" };
            var reservaConCheckIn = new Reserva
            {
                estado = "CONFIRMADA",
                Asignaciones = new List<Asignacion>
                {
                    new Asignacion { estado = "CONFIRMADA", checkIn = new CheckInEmb { idSql = 1, estado = "COMPLETADO", fechaRegistro = DateTime.UtcNow } }
                }
            };

            // Act
            var transCanceladaAConfirmada = reservaCancelada.ValidarTransicionEstado("CONFIRMADA");
            var transConCheckInACancelada = reservaConCheckIn.ValidarTransicionEstado("CANCELADA");

            // Assert
            Assert.False(transCanceladaAConfirmada.Permitida);
            Assert.Equal("CANCELADA", reservaCancelada.estado);
            Assert.False(transConCheckInACancelada.Permitida);
            Assert.Equal("CONFIRMADA", reservaConCheckIn.estado);
        }

        [Fact(DisplayName = "PU-06 | Estado de pago: pago rechazado (0000) nunca marca compra como PAGADA (RT-04 / DP-06)")]
        public void PU06_EstadoPago_PagoRechazado0000_NoMarcaCompraComoPagada()
        {
            // Arrange
            var ahora = DateTime.UtcNow;
            var reserva = Reserva.CrearNuevaReserva(100, "user-test-1", ahora);
            reserva.Asignaciones = new List<Asignacion> { new Asignacion { importeTramo = 450m, estado = "PENDIENTE" } };
            var compra = Compra.CrearNuevaCompra(100, reserva._id, 450m, ahora);

            var formRechazado = new Compra
            {
                metodoPagoForm = "TARJETA_CREDITO",
                marcaTarjetaForm = "VISA",
                nombreTitularForm = "CARLOS MENDOZA",
                numeroTarjetaForm = "4532111122220000",
                mesVencimientoForm = "12",
                anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                cvvForm = "123"
            };

            // Act
            var resultado = compra.ProcesarIntentoPagoSimulado(reserva, formRechazado, 1, 1, ahora);

            // Assert
            Assert.True(resultado.Exito);
            Assert.False(resultado.Aprobado);
            Assert.Equal("PENDIENTE", compra.estado);
            Assert.Null(compra.PagoAprobado);
            Assert.Empty(compra.comprobantes);
            Assert.Single(compra.pagos);
            Assert.Equal("RECHAZADO", compra.pagos[0].estado);
            Assert.Equal("0000", compra.pagos[0].ultimosCuatroDigitos);
        }

        [Fact(DisplayName = "PU-07 | Permisos: acción administrativa fuera del rol Pasajero es denegada (RF-005 / MOD-11)")]
        public void PU07_Permisos_AccionFueraDelRolAsignado_EsDenegada()
        {
            // Arrange: verificar atributos de autorización en controladores protegidos
            var attrAdmin = typeof(AdminController).GetCustomAttribute<AuthorizeAttribute>();
            var attrRoles = typeof(RolesController).GetCustomAttribute<AuthorizeAttribute>();
            var attrPermisos = typeof(PermisosController).GetCustomAttribute<AuthorizeAttribute>();

            var pasajero = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "Pasajero"),
                new Claim(ClaimTypes.Role, "Pasajero")
            }, "TestAuth"));

            // Assert: Pasajero no pertenece a los roles permitidos en Admin, Roles ni Permisos
            Assert.NotNull(attrAdmin);
            Assert.DoesNotContain("Pasajero", attrAdmin!.Roles ?? string.Empty);
            Assert.False(pasajero.IsInRole("Administrador"));
            Assert.False(pasajero.IsInRole("Superusuario"));

            Assert.NotNull(attrRoles);
            Assert.Equal("Superusuario", attrRoles!.Roles);

            Assert.NotNull(attrPermisos);
            Assert.Equal("Superusuario", attrPermisos!.Roles);
        }

        [Fact(DisplayName = "PU-08 | Validación de datos: campos obligatorios ausentes rechazados por MetadataType (RF-024 / RF-051)")]
        public void PU08_ValidacionDatos_CamposObligatoriosAusentes_SonRechazadosPorDataAnnotations()
        {
            // Arrange: registrar MetadataType como lo hace ASP.NET Core MVC y validar entidad Pasajero incompleta
            TypeDescriptor.AddProviderTransparent(
                new AssociatedMetadataTypeTypeDescriptionProvider(typeof(Pasajero), typeof(PasajeroMetadata)),
                typeof(Pasajero));

            var pasajeroIncompleto = new Pasajero
            {
                tipoDocumentoCodigo = "CEDULA",
                numeroDocumento = "",
                nombres = "",
                apellidos = ""
            };

            var contexto = new ValidationContext(pasajeroIncompleto);
            var resultados = new List<ValidationResult>();

            // Act
            bool esValidoMetadata = Validator.TryValidateObject(pasajeroIncompleto, contexto, resultados, validateAllProperties: true);
            string? errorNegocio = pasajeroIncompleto.ValidarReglasNegocio();

            // Assert
            Assert.False(esValidoMetadata);
            Assert.NotEmpty(resultados);
            Assert.NotNull(errorNegocio);
        }

        private static Ruta CrearRutaPrueba(string origen, string destino, decimal tarifa)
        {
            return new Ruta
            {
                _id = "6a0003000000000000000001",
                idSql = 1,
                activa = true,
                tarifaReferencial = tarifa,
                origen = new AeropuertoResumen { aeropuertoId = "6a0002000000000000000001", codigoIATA = origen, nombre = origen, localidad = origen },
                destino = new AeropuertoResumen { aeropuertoId = "6a0002000000000000000002", codigoIATA = destino, nombre = destino, localidad = destino }
            };
        }

        private static Vuelo CrearVueloPrueba(string origen, string destino, DateTime fecha, string salida, string llegada)
        {
            return new Vuelo
            {
                _id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
                idSql = 1,
                fechaOperacion = fecha,
                estado = "PROGRAMADO",
                ruta = new RutaVuelo
                {
                    rutaId = "6a0003000000000000000001",
                    tarifaReferencial = 450m,
                    origen = new AeropuertoResumen { aeropuertoId = "6a0002000000000000000001", codigoIATA = origen, nombre = origen, localidad = origen },
                    destino = new AeropuertoResumen { aeropuertoId = "6a0002000000000000000002", codigoIATA = destino, nombre = destino, localidad = destino }
                },
                frecuencia = new FrecuenciaVuelo { idSql = 1, diaSemana = Vuelo.ObtenerDiaSemanaIso(fecha), horaSalida = salida, horaLlegada = llegada }
            };
        }
    }
}
//********************************************
