//********************************************
// Fase 5 — Pruebas de Integración Políglota (SQL Server Identity + MongoDB)
// Verificación asíncrona real con limpieza automática (sin alterar la línea base)
//********************************************
using AerolineaVIP.Data;
using AerolineaVIP.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit;

namespace AerolineaVIP.Tests.Integracion
{
    public class IntegracionPoliglotaTests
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

        [Fact(DisplayName = "INT-01 | Separación de dominios (RT-06 / RT-07): Identity solo en SQL Server y 11 colecciones operacionales solo en MongoDB")]
        public async Task INT01_SeparacionDominios_SqlIdentityYMongoOperacional()
        {
            await using var sql = CrearSqlContext();
            var roles = await sql.Roles.Select(r => r.Name).ToListAsync();
            Assert.Contains("Superusuario", roles);
            Assert.Contains("Administrador", roles);
            Assert.Contains("Counter", roles);
            Assert.Contains("Pasajero", roles);

            var mongo = CrearMongoContext();
            var colecciones = await (await mongo.Database.ListCollectionNamesAsync()).ToListAsync();

            Assert.DoesNotContain("AspNetUsers", colecciones);
            Assert.DoesNotContain("AspNetRoles", colecciones);
            Assert.Contains("vuelos", colecciones);
            Assert.Contains("aeronaves", colecciones);
            Assert.Contains("reservas", colecciones);
            Assert.Contains("asignaciones", colecciones);
            Assert.Contains("compras", colecciones);
            Assert.Contains("pasajeros", colecciones);
            Assert.Contains("rutas", colecciones);
            Assert.Contains("aeropuertos", colecciones);
            Assert.Contains("itinerarios", colecciones);
            Assert.Contains("catalogos", colecciones);
            Assert.Contains("datosEmisor", colecciones);
        }

        [Fact(DisplayName = "INT-02 | Flota y Rutas oficiales (Anexos A y B): AV-01, AV-02 y AV-03 de 7 plazas y 4 aeropuertos EC")]
        public async Task INT02_FlotaYRutasOficiales_CoincidenConEnunciado()
        {
            var mongo = CrearMongoContext();
            var aeronaves = await mongo.Aeronaves.Find(Builders<Aeronave>.Filter.Empty).SortBy(a => a.matricula).ToListAsync();
            var aeropuertos = await mongo.Aeropuertos.Find(a => a.activo).ToListAsync();

            Assert.Equal(new[] { "AV-01", "AV-02", "AV-03" }, aeronaves.Select(a => a.matricula).ToArray());
            Assert.All(aeronaves, a =>
            {
                Assert.Equal(7, a.Capacidad);
                Assert.Equal(7, a.asientos.Count);
            });

            var codigosIata = aeropuertos.Select(a => a.codigoIATA).ToHashSet();
            Assert.Contains("UIO", codigosIata);
            Assert.Contains("GYE", codigosIata);
            Assert.Contains("MEC", codigosIata);
            Assert.Contains("GPS", codigosIata);
        }

        [Fact(DisplayName = "INT-03 | Ciclo transaccional completo en MongoDB (Reserva -> Pago rechazado -> Pago aprobado -> Check-in -> Limpieza)")]
        public async Task INT03_CicloTransaccionalCompleto_PersisteYLimpiaBaseDatos()
        {
            var mongo = CrearMongoContext();
            await using var sql = CrearSqlContext();

            var pasajeroIdentity = await sql.Users.FirstAsync(u => u.UserName == "Pasajero");
            var rutaGye = await mongo.Rutas.Find(r => r.origen.codigoIATA == "UIO" && r.destino.codigoIATA == "GYE").FirstAsync();
            var av02 = await mongo.Aeronaves.Find(a => a.matricula == "AV-02").FirstAsync();
            var frecMartes = rutaGye.frecuencias.First(f => f.diaSemana == 2);

            string? vueloId = null;
            string? reservaId = null;
            string? asignacionId = null;
            string? compraId = null;
            string? pasajeroId = null;

            long baseVuelos = await mongo.Vuelos.CountDocumentsAsync(Builders<Vuelo>.Filter.Empty);
            long baseReservas = await mongo.Reservas.CountDocumentsAsync(Builders<Reserva>.Filter.Empty);

            try
            {
                var ahora = DateTime.UtcNow;
                var fechaPrueba = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc); // Martes futuro

                // 1. Insertar vuelo temporal
                var ultimoVuelo = await mongo.Vuelos.Find(Builders<Vuelo>.Filter.Empty).SortByDescending(v => v.idSql).FirstOrDefaultAsync();
                var vuelo = Vuelo.ConstruirDesdeFrecuencia(rutaGye, frecMartes, fechaPrueba, av02, "PROGRAMADO");
                vuelo.idSql = (ultimoVuelo?.idSql ?? 0) + 1;
                await mongo.Vuelos.InsertOneAsync(vuelo);
                vueloId = vuelo._id;

                // 2. Insertar pasajero ficticio válido
                var ultimoPax = await mongo.Pasajeros.Find(Builders<Pasajero>.Filter.Empty).SortByDescending(p => p.idSql).FirstOrDefaultAsync();
                var paxForm = new Pasajero
                {
                    tipoDocumentoCodigo = "CEDULA",
                    numeroDocumento = "1710034065",
                    nombres = "Carlos Eduardo",
                    apellidos = "Mendoza Loor",
                    correo = "carlos.int@aerolineavip.com",
                    telefono = "0998765432"
                };
                Assert.Null(paxForm.ValidarReglasNegocio());
                var paxDoc = paxForm.ConstruirEntidadParaInsercion((ultimoPax?.idSql ?? 0) + 1, "Cédula de Identidad", ahora);
                await mongo.Pasajeros.InsertOneAsync(paxDoc);
                pasajeroId = paxDoc._id;

                // 3. Crear reserva PENDIENTE + asignación asiento 1D
                var ultimaRes = await mongo.Reservas.Find(Builders<Reserva>.Filter.Empty).SortByDescending(r => r.idSql).FirstOrDefaultAsync();
                var reserva = Reserva.CrearNuevaReserva((ultimaRes?.idSql ?? 0) + 1, pasajeroIdentity.Id, ahora);
                await mongo.Reservas.InsertOneAsync(reserva);
                reservaId = reserva._id;

                var ultimaAsig = await mongo.Asignaciones.Find(Builders<Asignacion>.Filter.Empty).SortByDescending(a => a.idSql).FirstOrDefaultAsync();
                var asig = new Asignacion
                {
                    _id = ObjectId.GenerateNewId().ToString(),
                    idSql = (ultimaAsig?.idSql ?? 0) + 1,
                    reservaId = reserva._id,
                    pasajeroId = paxDoc._id,
                    vueloId = vuelo._id,
                    numeroAsiento = 1,
                    importeTramo = vuelo.Precio,
                    estado = "PENDIENTE",
                    fechaAsignacion = ahora
                };
                await mongo.Asignaciones.InsertOneAsync(asig);
                asignacionId = asig._id;

                // 4. Procesar pago simulado rechazado (0000) y luego aprobado
                reserva.Asignaciones = new List<Asignacion> { asig };
                var ultimaCompra = await mongo.Compras.Find(Builders<Compra>.Filter.Empty).SortByDescending(c => c.idSql).FirstOrDefaultAsync();
                var compra = Compra.CrearNuevaCompra((ultimaCompra?.idSql ?? 0) + 1, reserva._id, vuelo.Precio, ahora);

                var formRechazo = new Compra
                {
                    metodoPagoForm = "TARJETA_CREDITO",
                    marcaTarjetaForm = "VISA",
                    nombreTitularForm = "CARLOS MENDOZA",
                    numeroTarjetaForm = "4532111122220000",
                    mesVencimientoForm = "12",
                    anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                    cvvForm = "123"
                };
                var resRechazo = compra.ProcesarIntentoPagoSimulado(reserva, formRechazo, 9001, 9001, ahora);
                Assert.False(resRechazo.Aprobado);

                var formOk = new Compra
                {
                    metodoPagoForm = "TARJETA_CREDITO",
                    marcaTarjetaForm = "VISA",
                    nombreTitularForm = "CARLOS MENDOZA",
                    numeroTarjetaForm = "4532111122229010",
                    mesVencimientoForm = "12",
                    anioVencimientoForm = (DateTime.UtcNow.Year + 2).ToString(),
                    cvvForm = "123"
                };
                var resOk = compra.ProcesarIntentoPagoSimulado(reserva, formOk, 9002, 9002, ahora.AddSeconds(5));
                Assert.True(resOk.Aprobado);

                await mongo.Compras.InsertOneAsync(compra);
                compraId = compra._id;

                await mongo.Reservas.UpdateOneAsync(r => r._id == reserva._id, Builders<Reserva>.Update.Set(r => r.estado, "CONFIRMADA").Set(r => r.fechaExpiracion, null));
                await mongo.Asignaciones.UpdateOneAsync(a => a._id == asig._id, Builders<Asignacion>.Update.Set(a => a.estado, "CONFIRMADA"));

                // 5. Registrar Check-in
                var ci = Asignacion.CrearCheckInCompletado(9001, ahora.AddSeconds(10));
                await mongo.Asignaciones.UpdateOneAsync(a => a._id == asig._id, Builders<Asignacion>.Update.Set(a => a.checkIn, ci));

                var asigGuardada = await mongo.Asignaciones.Find(a => a._id == asig._id).FirstAsync();
                Assert.True(asigGuardada.TieneCheckIn);
                Assert.Equal("CONFIRMADA", asigGuardada.estado);
            }
            finally
            {
                if (compraId != null) await mongo.Compras.DeleteOneAsync(c => c._id == compraId);
                if (asignacionId != null) await mongo.Asignaciones.DeleteOneAsync(a => a._id == asignacionId);
                if (reservaId != null) await mongo.Reservas.DeleteOneAsync(r => r._id == reservaId);
                if (vueloId != null) await mongo.Vuelos.DeleteOneAsync(v => v._id == vueloId);
                if (pasajeroId != null) await mongo.Pasajeros.DeleteOneAsync(p => p._id == pasajeroId);
            }

            // Verificar que la base quedó exactamente igual que antes de la prueba
            Assert.Equal(baseVuelos, await mongo.Vuelos.CountDocumentsAsync(Builders<Vuelo>.Filter.Empty));
            Assert.Equal(baseReservas, await mongo.Reservas.CountDocumentsAsync(Builders<Reserva>.Filter.Empty));
        }
    }
}
//********************************************
