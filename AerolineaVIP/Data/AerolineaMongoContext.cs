//********************************************
// Contexto MongoDB asíncrono para las 11 colecciones de AerolineaVIP_MongoBD
//********************************************
using System.Collections.Concurrent;
using AerolineaVIP.Models;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;

namespace AerolineaVIP.Data
{
    public class AerolineaMongoContext
    {
        // Semáforos asíncronos por vuelo para prevenir sobreventa ante solicitudes concurrentes (RF-050 / CP-013)
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> _semaforosVuelo = new();

        public static SemaphoreSlim ObtenerSemaforoVuelo(string vueloId)
        {
            return _semaforosVuelo.GetOrAdd(vueloId, _ => new SemaphoreSlim(1, 1));
        }

        public IMongoDatabase Database { get; }
        public IMongoCollection<Catalogo> Catalogos { get; }
        public IMongoCollection<Aeropuerto> Aeropuertos { get; }
        public IMongoCollection<Ruta> Rutas { get; }
        public IMongoCollection<Aeronave> Aeronaves { get; }
        public IMongoCollection<Vuelo> Vuelos { get; }
        public IMongoCollection<Pasajero> Pasajeros { get; }
        public IMongoCollection<Itinerario> Itinerarios { get; }
        public IMongoCollection<Reserva> Reservas { get; }
        public IMongoCollection<Asignacion> Asignaciones { get; }
        public IMongoCollection<Compra> Compras { get; }
        public IMongoCollection<DatosEmisor> DatosEmisor { get; }

        public AerolineaMongoContext(IOptions<MongoDbSettings> settings)
        {
            var config = settings.Value;
            if (string.IsNullOrWhiteSpace(config.ConnectionString) || string.IsNullOrWhiteSpace(config.DatabaseName))
            {
                throw new InvalidOperationException("La configuración 'MongoDbSettings' en appsettings.json es obligatoria.");
            }

            var client = new MongoClient(config.ConnectionString);
            Database = client.GetDatabase(config.DatabaseName);

            Catalogos = Database.GetCollection<Catalogo>("catalogos");
            Aeropuertos = Database.GetCollection<Aeropuerto>("aeropuertos");
            Rutas = Database.GetCollection<Ruta>("rutas");
            Aeronaves = Database.GetCollection<Aeronave>("aeronaves");
            Vuelos = Database.GetCollection<Vuelo>("vuelos");
            Pasajeros = Database.GetCollection<Pasajero>("pasajeros");
            Itinerarios = Database.GetCollection<Itinerario>("itinerarios");
            Reservas = Database.GetCollection<Reserva>("reservas");
            Asignaciones = Database.GetCollection<Asignacion>("asignaciones");
            Compras = Database.GetCollection<Compra>("compras");
            DatosEmisor = Database.GetCollection<DatosEmisor>("datosEmisor");
        }

        // Verifica conectividad con MongoDB de forma asíncrona (RT-09)
        public async Task<bool> ProbarConexionAsync()
        {
            var resultado = await Database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1));
            return resultado != null;
        }

        // Obtiene las asignaciones que actualmente ocupan asiento (CONFIRMADA o PENDIENTE vigente)
        public async Task<List<Asignacion>> ObtenerAsignacionesQueOcupanAsync(FilterDefinition<Asignacion> filtroAdicional)
        {
            var estadosQueOcupan = await Catalogos
                .Find(c => c.tipo == "EstadoAsignacion" && c.ocupaInventario == true)
                .Project(c => c.codigo)
                .ToListAsync();

            if (estadosQueOcupan.Count == 0)
            {
                estadosQueOcupan = new List<string> { "CONFIRMADA", "PENDIENTE" };
            }

            var filtroEstado = Builders<Asignacion>.Filter.In(a => a.estado, estadosQueOcupan);
            var filtroFinal = filtroAdicional == null
                ? filtroEstado
                : Builders<Asignacion>.Filter.And(filtroEstado, filtroAdicional);

            var asignaciones = await Asignaciones.Find(filtroFinal).ToListAsync();

            // Excluir asignaciones PENDIENTES cuya reserva ya expiró por tiempo de retención (DP-07)
            var idsReservaPendiente = asignaciones
                .Where(a => a.estado == "PENDIENTE")
                .Select(a => a.reservaId)
                .Distinct()
                .ToList();

            if (idsReservaPendiente.Count > 0)
            {
                var ahoraUtc = DateTime.UtcNow;
                var reservasExpiradas = await Reservas
                    .Find(r => idsReservaPendiente.Contains(r._id) && r.estado == "PENDIENTE" && r.fechaExpiracion != null && r.fechaExpiracion < ahoraUtc)
                    .Project(r => r._id)
                    .ToListAsync();

                if (reservasExpiradas.Count > 0)
                {
                    var setExpiradas = reservasExpiradas.ToHashSet();
                    asignaciones = asignaciones
                        .Where(a => !(a.estado == "PENDIENTE" && setExpiradas.Contains(a.reservaId)))
                        .ToList();
                }
            }

            return asignaciones;
        }

        // Traduce errores de escritura de MongoDB sin exponer detalles técnicos internos (RT-08)
        public static string TraducirErrorMongo(MongoWriteException ex, string entidad = "el registro")
        {
            if (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
                return $"No se pudo guardar {entidad}: ya existe un registro con los mismos datos únicos.";
            if (ex.WriteError?.Code == 121)
                return $"No se pudo guardar {entidad}: los datos no cumplen las reglas de validación de la base de datos.";
            return $"No se pudo completar la operación sobre {entidad}. Intente nuevamente.";
        }
    }
}
//********************************************
