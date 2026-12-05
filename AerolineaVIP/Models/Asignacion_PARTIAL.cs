//********************************************
// Clase parcial, lógica de negocio y Metadata: Asignacion (Check-In DP-12)
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(AsignacionMetadata))]
    public partial class Asignacion
    {
        // Referencias cargadas en memoria para vistas sin ViewModel (no se guardan en MongoDB)
        [BsonIgnore, ValidateNever]
        public Pasajero? PasajeroDetalle { get; set; }

        [BsonIgnore, ValidateNever]
        public Vuelo? VueloDetalle { get; set; }

        [BsonIgnore, ValidateNever]
        public Reserva? ReservaDetalle { get; set; }

        [BsonIgnore, ValidateNever]
        public string CodigoAsiento => Aeronave.MapearNumeroACodigo(numeroAsiento);

        [BsonIgnore, ValidateNever]
        public bool TieneCheckIn => checkIn != null && checkIn.estado == "COMPLETADO";

        [BsonIgnore, ValidateNever]
        public string ImporteTexto => "$ " + importeTramo.ToString("N2", CultureInfo.InvariantCulture);

        // Valida elegibilidad para Check-in (DP-12 / RF-035 / RF-037)
        public (bool Elegible, string Motivo) EvaluarElegibilidadCheckIn(Reserva? reserva, Compra? compra, bool esAsistenciaCounter = false)
        {
            return EvaluarElegibilidadCheckIn(reserva, compra, DateTime.UtcNow, esAsistenciaCounter);
        }

        //********************************************
        public (bool Elegible, string Motivo) EvaluarElegibilidadCheckIn(Reserva? reserva, Compra? compra, DateTime ahoraUtc, bool esAsistenciaCounter = false)
        {
            if (TieneCheckIn)
                return (false, "El pasajero ya cuenta con check-in completado.");

            if (estado != "CONFIRMADA")
                return (false, "La asignación de asiento debe estar en estado CONFIRMADA.");

            if (reserva == null || reserva.estado != "CONFIRMADA")
                return (false, "La reserva debe estar CONFIRMADA para habilitar el check-in.");

            if (compra == null || compra.estado != "PAGADA")
                return (false, "La compra asociada debe registrar un pago APROBADO (estado PAGADA).");

            if (VueloDetalle != null && VueloDetalle.estado == "CANCELADO")
                return (false, "El vuelo se encuentra cancelado.");

            if (VueloDetalle != null && VueloDetalle.estado == "COMPLETADO")
                return (false, "El vuelo ya fue completado.");

            // Ventana temporal DP-12 (entre 24h y 2h antes para web; counter permite asistencia de emergencia)
            if (VueloDetalle != null && !esAsistenciaCounter)
            {
                double horasRestantes = (VueloDetalle.FechaHoraSalidaUtc - ahoraUtc).TotalHours;
                if (horasRestantes < 2 && horasRestantes > 0)
                {
                    return (false, "El check-in en línea cierra 2 horas antes de la salida. Acuda al mostrador del aeropuerto.");
                }
            }

            return (true, "Elegible para check-in en línea.");
        }

        public static CheckInEmb CrearCheckInCompletado(int siguienteIdSql, DateTime ahoraUtc)
        {
            return new CheckInEmb
            {
                idSql = siguienteIdSql,
                fechaRegistro = ahoraUtc,
                estado = "COMPLETADO"
            };
        }
        //********************************************
    }

    public class AsignacionMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Asiento")]
        [Range(1, 7, ErrorMessage = "El número de asiento debe estar entre 1 y 7 (capacidad Phenom 300E).")]
        public int numeroAsiento { get; set; }

        [Display(Name = "Importe del tramo")]
        public decimal importeTramo { get; set; }

        [Display(Name = "Estado")]
        [Required]
        public string estado { get; set; } = default!;
    }
}
//********************************************
