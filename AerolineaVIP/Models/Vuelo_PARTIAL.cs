//********************************************
// Clase parcial, lógica de negocio y Metadata: Vuelo
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(VueloMetadata))]
    public partial class Vuelo
    {
        // ---------- CAMPOS DEL FORMULARIO (no se guardan en MongoDB) ----------
        [BsonIgnore]
        public int? frecuenciaIdSql { get; set; }

        [BsonIgnore]
        public string? aeronaveId { get; set; }

        // ---------- LÓGICA DE NEGOCIO (cálculos) ----------
        private static readonly string[] Dias = { "", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo" };

        [BsonIgnore, ValidateNever]
        public int AsientosOcupados { get; set; }

        [BsonIgnore, ValidateNever]
        public List<AsientoVuelo> Asientos { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public string CodigoVuelo => "VIP" + idSql.ToString("D4");

        [BsonIgnore, ValidateNever]
        public decimal Precio => ruta?.tarifaReferencial ?? 450m;

        [BsonIgnore, ValidateNever]
        public decimal TarifaFlex => Math.Round(Precio * 1.35m, 2);

        [BsonIgnore, ValidateNever]
        public string PrecioTexto => "$ " + Precio.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string RutaTexto => ruta != null ? ruta.origen.codigoIATA + " → " + ruta.destino.codigoIATA : string.Empty;

        [BsonIgnore, ValidateNever]
        public string OrigenTexto => ruta != null ? ruta.origen.nombre + " (" + ruta.origen.localidad + ")" : string.Empty;

        [BsonIgnore, ValidateNever]
        public string DestinoTexto => ruta != null ? ruta.destino.nombre + " (" + ruta.destino.localidad + ")" : string.Empty;

        [BsonIgnore, ValidateNever]
        public string FechaTexto => fechaOperacion.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string DiaTexto => frecuencia != null && frecuencia.diaSemana >= 1 && frecuencia.diaSemana <= 7 ? Dias[frecuencia.diaSemana] : "";

        [BsonIgnore, ValidateNever]
        public string HorarioTexto => frecuencia != null ? Hora(frecuencia.horaSalida) + " - " + Hora(frecuencia.horaLlegada) : "";

        [BsonIgnore, ValidateNever]
        public string DuracionTexto
        {
            get
            {
                if (frecuencia == null || !TimeSpan.TryParse(frecuencia.horaSalida, out var salida) || !TimeSpan.TryParse(frecuencia.horaLlegada, out var llegada))
                    return "1h 00m";
                var dur = llegada >= salida ? llegada - salida : llegada.Add(TimeSpan.FromHours(24)) - salida;
                return dur.Hours > 0 ? $"{dur.Hours}h {dur.Minutes:D2}m" : $"{dur.Minutes} min";
            }
        }

        [BsonIgnore, ValidateNever]
        public bool TieneAeronave => aeronave != null;

        [BsonIgnore, ValidateNever]
        public string AeronaveTexto => aeronave == null ? "Sin aeronave asignada" : aeronave.matricula + " · " + aeronave.fabricante + " " + aeronave.modelo;

        [BsonIgnore, ValidateNever]
        public int? Capacidad => aeronave?.capacidadAsientos;

        [BsonIgnore, ValidateNever]
        public int? AsientosDisponibles => aeronave == null ? null : Math.Max(0, aeronave.capacidadAsientos - AsientosOcupados);

        [BsonIgnore, ValidateNever]
        public string DisponibilidadTexto => AsientosDisponibles == null ? "Sin aeronave" : AsientosDisponibles + " de " + Capacidad;

        [BsonIgnore, ValidateNever]
        public string ClaseDisponibilidad => AsientosDisponibles == null ? "text-bg-secondary" : AsientosDisponibles == 0 ? "text-bg-danger" : "text-bg-success";

        [BsonIgnore, ValidateNever]
        public double PorcentajeOcupacion => Capacidad is > 0 ? Math.Round((double)AsientosOcupados / Capacidad.Value * 100.0, 1) : 0;

        [BsonIgnore, ValidateNever]
        public DateTime FechaHoraSalidaUtc
        {
            get
            {
                if (frecuencia != null && TimeSpan.TryParse(frecuencia.horaSalida, out var hora))
                {
                    return fechaOperacion.Date.Add(hora);
                }
                return fechaOperacion.Date;
            }
        }

        private static string Hora(string hora)
        {
            return !string.IsNullOrEmpty(hora) && hora.Length >= 5 ? hora.Substring(0, 5) : hora ?? string.Empty;
        }

        // Cuenta cuántos asientos ocupa cada vuelo y lo asigna a cada vuelo de la lista
        public static void CalcularOcupacion(IEnumerable<Vuelo> vuelos, IEnumerable<Asignacion> asignacionesQueOcupan)
        {
            var ocupadosPorVuelo = asignacionesQueOcupan
                .GroupBy(a => a.vueloId)
                .ToDictionary(g => g.Key, g => g.Count());

            foreach (var vuelo in vuelos)
            {
                vuelo.AsientosOcupados = ocupadosPorVuelo.GetValueOrDefault(vuelo._id, 0);
            }
        }

        // Arma el listado de 7 asientos de la cabina Phenom 300E diferenciando DISPONIBLE / RESERVADO / OCUPADO
        public void CalcularAsientos(Aeronave? aeronaveCompleta, IEnumerable<Asignacion> asignacionesQueOcupan, IEnumerable<string>? seleccionados = null)
        {
            var mapaAsignaciones = asignacionesQueOcupan
                .Where(a => a.vueloId == _id)
                .GroupBy(a => a.numeroAsiento)
                .ToDictionary(g => g.Key, g => g.First());

            var setSeleccionados = new HashSet<string>(seleccionados ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);

            var asientosBase = aeronaveCompleta?.asientos != null && aeronaveCompleta.asientos.Count > 0
                ? aeronaveCompleta.asientos
                : Aeronave.GenerarAsientosPhenom300E();

            AsientosOcupados = mapaAsignaciones.Count;
            Asientos = asientosBase
                .OrderBy(a => a.numeroAsiento)
                .Select(a =>
                {
                    string estadoVisual = "DISPONIBLE";
                    if (mapaAsignaciones.TryGetValue(a.numeroAsiento, out var asig))
                    {
                        estadoVisual = asig.estado == "CONFIRMADA" ? "OCUPADO" : "RESERVADO";
                    }

                    return new AsientoVuelo
                    {
                        NumeroAsiento = a.numeroAsiento,
                        Codigo = a.codigo,
                        Fila = a.fila,
                        Lado = a.lado,
                        Ubicacion = a.ubicacion,
                        EstadoVisual = estadoVisual,
                        Ocupado = estadoVisual != "DISPONIBLE",
                        EsSeleccionado = estadoVisual == "DISPONIBLE" && setSeleccionados.Contains(a.codigo)
                    };
                })
                .ToList();
        }

        //********************************************
        // Reglas de negocio centralizadas en el Modelo (PU-01, PU-02, PU-04, RT-01..RT-03, DP-02, DP-03)
        public const int CapacidadMaximaPhenom300E = 7;
        public const int MinutosTurnaroundMinimo = 60;

        public static int ObtenerDiaSemanaIso(DateTime fecha)
        {
            return fecha.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)fecha.DayOfWeek;
        }

        public static string NombreDiaSemana(int diaSemana)
        {
            return diaSemana >= 1 && diaSemana <= 7 ? Dias[diaSemana] : diaSemana.ToString();
        }

        // Valida selección de asientos y límite inalterable de 7 plazas (RT-01 / RF-015 / PU-01 / PU-04 / CP-009 / CP-012)
        public static (bool Valido, string? Error, List<string> CodigosNormalizados) ValidarSeleccionAsientos(
            IEnumerable<Asignacion> asignacionesOcupadas,
            IEnumerable<string> codigosSolicitados)
        {
            var codigos = (codigosSolicitados ?? Enumerable.Empty<string>())
                .Select(c => (c ?? string.Empty).Trim().ToUpperInvariant())
                .Where(c => !string.IsNullOrEmpty(c))
                .Distinct()
                .ToList();

            if (codigos.Count == 0 || codigos.Count > CapacidadMaximaPhenom300E)
            {
                return (false, "Debe seleccionar entre 1 y 7 asientos disponibles.", codigos);
            }

            foreach (var cod in codigos)
            {
                if (!Aeronave.EsCodigoAsientoValido(cod))
                {
                    return (false, $"El asiento '{cod}' no pertenece a la cabina Embraer Phenom 300E (1D, 2D, 2I, 3D, 3I, 4D, 4I).", codigos);
                }
            }

            var listaOcupadas = asignacionesOcupadas.ToList();
            if (listaOcupadas.Count + codigos.Count > CapacidadMaximaPhenom300E)
            {
                return (false, "La solicitud supera la capacidad máxima de 7 asientos disponibles en la aeronave.", codigos);
            }

            var numerosOcupados = listaOcupadas.Select(a => a.numeroAsiento).ToHashSet();
            foreach (var cod in codigos)
            {
                int num = Aeronave.MapearCodigoANumero(cod);
                if (numerosOcupados.Contains(num))
                {
                    return (false, $"El asiento {cod} ya no está disponible. Por favor seleccione otro.", codigos);
                }
            }

            return (true, null, codigos);
        }

        // Valida programación de vuelo: día autorizado, aeronave disponible, solapamiento y turnaround 60 min (PU-02 / CP-006 / CP-010 / CP-011)
        public static (bool Valido, string? Campo, string? Error) ValidarProgramacionVuelo(
            Ruta? ruta,
            FrecuenciaRuta? frecuencia,
            DateTime fechaOperacion,
            Aeronave? aeronave,
            IEnumerable<Vuelo> vuelosMismoDiaAeronave,
            bool existeVueloDuplicado,
            bool tieneAsientosAsignados = false,
            Vuelo? original = null)
        {
            if (ruta == null || frecuencia == null)
            {
                return (false, nameof(frecuenciaIdSql), "La frecuencia seleccionada no existe.");
            }

            int diaFecha = ObtenerDiaSemanaIso(fechaOperacion.Date);
            if (diaFecha != frecuencia.diaSemana)
            {
                return (false, nameof(fechaOperacion),
                    $"La frecuencia seleccionada solo opera los {NombreDiaSemana(frecuencia.diaSemana)}. La fecha {fechaOperacion:dd/MM/yyyy} corresponde a {NombreDiaSemana(diaFecha)}.");
            }

            if (existeVueloDuplicado)
            {
                return (false, string.Empty, "Ya existe un vuelo programado para esa misma frecuencia y fecha.");
            }

            if (original != null && tieneAsientosAsignados)
            {
                if (original.frecuencia.idSql != frecuencia.idSql || original.fechaOperacion.Date != fechaOperacion.Date)
                {
                    return (false, string.Empty, "No se puede cambiar la frecuencia ni la fecha de un vuelo que ya tiene asientos asignados.");
                }
                if (aeronave == null)
                {
                    return (false, nameof(aeronaveId), "No se puede retirar la aeronave de un vuelo que ya tiene asientos asignados.");
                }
            }

            if (aeronave != null)
            {
                if (!aeronave.EstaDisponibleParaVuelo())
                {
                    return (false, nameof(aeronaveId), $"La aeronave {aeronave.matricula} se encuentra en estado {aeronave.estado} y no está disponible para operar.");
                }

                if (TimeSpan.TryParse(frecuencia.horaSalida, out var salidaNueva) &&
                    TimeSpan.TryParse(frecuencia.horaLlegada, out var llegadaNueva))
                {
                    foreach (var otro in vuelosMismoDiaAeronave)
                    {
                        if (original != null && otro._id == original._id) continue;
                        if (otro.estado == "CANCELADO") continue;
                        if (!TimeSpan.TryParse(otro.frecuencia.horaSalida, out var salidaOtro) ||
                            !TimeSpan.TryParse(otro.frecuencia.horaLlegada, out var llegadaOtro)) continue;

                        bool seSolapan = salidaNueva < llegadaOtro && salidaOtro < llegadaNueva;
                        if (seSolapan)
                        {
                            return (false, nameof(aeronaveId),
                                $"Conflicto horario: la aeronave {aeronave.matricula} ya tiene asignado el vuelo {otro.CodigoVuelo} ({otro.HorarioTexto}) el {fechaOperacion:dd/MM/yyyy}.");
                        }

                        double brechaAntes = (salidaNueva - llegadaOtro).TotalMinutes;
                        double brechaDespues = (salidaOtro - llegadaNueva).TotalMinutes;
                        if ((brechaAntes >= 0 && brechaAntes < MinutosTurnaroundMinimo) ||
                            (brechaDespues >= 0 && brechaDespues < MinutosTurnaroundMinimo))
                        {
                            return (false, nameof(aeronaveId),
                                $"Turnaround insuficiente: la aeronave {aeronave.matricula} requiere un mínimo de {MinutosTurnaroundMinimo} minutos en tierra respecto al vuelo {otro.CodigoVuelo} ({otro.HorarioTexto}).");
                        }
                    }
                }
            }

            return (true, null, null);
        }

        public static Vuelo ConstruirDesdeFrecuencia(
            Ruta ruta,
            FrecuenciaRuta frecuencia,
            DateTime fechaOperacion,
            Aeronave? aeronave,
            string estado,
            Vuelo? original = null)
        {
            return new Vuelo
            {
                _id = original?._id ?? ObjectId.GenerateNewId().ToString(),
                idSql = original?.idSql ?? 0,
                fechaOperacion = DateTime.SpecifyKind(fechaOperacion.Date, DateTimeKind.Utc),
                estado = string.IsNullOrWhiteSpace(estado) ? "PROGRAMADO" : estado.Trim().ToUpperInvariant(),
                ruta = new RutaVuelo
                {
                    rutaId = ruta._id,
                    tarifaReferencial = ruta.tarifaReferencial,
                    origen = new AeropuertoResumen
                    {
                        aeropuertoId = ruta.origen.aeropuertoId,
                        codigoIATA = ruta.origen.codigoIATA,
                        nombre = ruta.origen.nombre,
                        localidad = ruta.origen.localidad
                    },
                    destino = new AeropuertoResumen
                    {
                        aeropuertoId = ruta.destino.aeropuertoId,
                        codigoIATA = ruta.destino.codigoIATA,
                        nombre = ruta.destino.nombre,
                        localidad = ruta.destino.localidad
                    }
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
                    fabricante = aeronave.modelo.fabricante,
                    modelo = aeronave.modelo.nombre,
                    capacidadAsientos = aeronave.modelo.capacidadAsientos
                }
            };
        }
        //********************************************
    }

    public class VueloMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Fecha de operación")]
        [Required(ErrorMessage = "La fecha de operación es obligatoria.")]
        [DataType(DataType.Date)]
        public DateTime fechaOperacion { get; set; }

        [Display(Name = "Estado")]
        [Required(ErrorMessage = "El estado es obligatorio.")]
        [StringLength(20)]
        public string estado { get; set; } = default!;

        [Display(Name = "Ruta")]
        [ValidateNever]
        public RutaVuelo ruta { get; set; } = default!;

        [Display(Name = "Frecuencia")]
        [ValidateNever]
        public FrecuenciaVuelo frecuencia { get; set; } = default!;

        [Display(Name = "Aeronave")]
        public AeronaveVuelo? aeronave { get; set; }

        [Display(Name = "Frecuencia (ruta, día y horario)")]
        [Required(ErrorMessage = "Seleccione una frecuencia.")]
        public int? frecuenciaIdSql { get; set; }

        [Display(Name = "Aeronave")]
        public string? aeronaveId { get; set; }
    }

    // Clase auxiliar de dominio para representar el estado de cada asiento del Phenom 300E
    public class AsientoVuelo
    {
        public int NumeroAsiento { get; set; }
        public string Codigo { get; set; } = string.Empty;
        public int Fila { get; set; }
        public string Lado { get; set; } = string.Empty;
        public string Ubicacion { get; set; } = string.Empty;
        public bool Ocupado { get; set; }
        public string EstadoVisual { get; set; } = "DISPONIBLE";
        public bool EsSeleccionado { get; set; }

        public string EstadoTexto => EstadoVisual switch
        {
            "OCUPADO" => "Ocupado",
            "RESERVADO" => "Reservado",
            _ => "Disponible"
        };

        public string ClaseEstado => EstadoVisual switch
        {
            "OCUPADO" => "text-bg-danger",
            "RESERVADO" => "bg-purple text-white",
            _ => "text-bg-success"
        };
    }
}
//********************************************
