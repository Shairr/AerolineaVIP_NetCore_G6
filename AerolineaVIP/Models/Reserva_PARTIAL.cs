//********************************************
// Clase parcial, lógica de negocio y Metadata: Reserva (DP-07 y DP-08)
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(ReservaMetadata))]
    public partial class Reserva
    {
        // Propiedades auxiliares de navegación/resumen (no se guardan en MongoDB)
        [BsonIgnore, ValidateNever]
        public List<Asignacion> Asignaciones { get; set; } = new();

        [BsonIgnore, ValidateNever]
        public Compra? CompraAsociada { get; set; }

        [BsonIgnore, ValidateNever]
        public Vuelo? VueloPrincipal { get; set; }

        [BsonIgnore, ValidateNever]
        public string? NombreUsuarioTitular { get; set; }

        [BsonIgnore, ValidateNever]
        public decimal TotalReserva => Asignaciones.Sum(a => a.importeTramo);

        [BsonIgnore, ValidateNever]
        public string TotalTexto => "$ " + TotalReserva.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string FechaCreacionTexto => fechaCreacion.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string FechaExpiracionTexto => fechaExpiracion.HasValue
            ? fechaExpiracion.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : "Sin vencimiento";

        [BsonIgnore, ValidateNever]
        public bool EstaExpirada => estado == "PENDIENTE" && fechaExpiracion.HasValue && fechaExpiracion.Value < DateTime.UtcNow;

        [BsonIgnore, ValidateNever]
        public bool TieneCheckInCompletado => Asignaciones.Any(a => a.checkIn != null && a.checkIn.estado == "COMPLETADO");

        [BsonIgnore, ValidateNever]
        public string ClaseEstado => estado switch
        {
            "CONFIRMADA" => "bg-success",
            "PENDIENTE" => "bg-warning text-dark",
            "CANCELADA" => "bg-danger",
            "EXPIRADA" => "bg-secondary",
            _ => "bg-secondary"
        };

        // Política DP-08: cálculo de penalidad y crédito académico al cancelar
        public (bool PermiteCancelar, string MensajePolitica, decimal Penalidad, decimal CreditoAFavor) EvaluarCancelacion(DateTime? fechaSalidaVueloUtc)
        {
            if (estado == "CANCELADA" || estado == "EXPIRADA")
            {
                return (false, "La reserva ya se encuentra cancelada o expirada.", 0m, 0m);
            }

            if (TieneCheckInCompletado)
            {
                return (false, "No se admite la cancelación de reservas con check-in ya completado (RG-14).", 0m, 0m);
            }

            if (VueloPrincipal != null && VueloPrincipal.estado == "COMPLETADO")
            {
                return (false, "No se puede cancelar una reserva cuyo vuelo ya fue completado (RG-14).", 0m, 0m);
            }

            if (estado == "PENDIENTE")
            {
                return (true, "Reserva pendiente de pago: cancelación sin costo ni penalidad.", 0m, 0m);
            }

            decimal montoPagado = CompraAsociada?.importe ?? TotalReserva;
            if (fechaSalidaVueloUtc.HasValue && (fechaSalidaVueloUtc.Value - DateTime.UtcNow).TotalHours > 24)
            {
                decimal penalidad = Math.Round(montoPagado * 0.20m, 2);
                decimal credito = Math.Round(montoPagado - penalidad, 2);
                return (true, "Cancelación con más de 24 horas de anticipación: aplica una penalidad del 20% y el 80% se mantiene como crédito a favor.", penalidad, credito);
            }

            return (true, "Cancelación con menos de 24 horas de anticipación: se liberan los asientos sin reembolso.", montoPagado, 0m);
        }

        public static string GenerarCodigoReserva(int siguienteIdSql)
        {
            return "RV" + siguienteIdSql.ToString("D8");
        }

        //********************************************
        // Reglas de negocio centralizadas en el Modelo (DP-07, DP-08, RF-021, RF-023, PU-05)
        public const int MinutosRetencionPendiente = 20;

        public static Reserva CrearNuevaReserva(int siguienteIdSql, string usuarioId, DateTime ahoraUtc)
        {
            return new Reserva
            {
                _id = ObjectId.GenerateNewId().ToString(),
                idSql = siguienteIdSql,
                codigoReserva = GenerarCodigoReserva(siguienteIdSql),
                usuarioId = usuarioId,
                fechaCreacion = ahoraUtc,
                fechaExpiracion = ahoraUtc.AddMinutes(MinutosRetencionPendiente),
                estado = "PENDIENTE"
            };
        }

        // Máquina de estados estricta de Reserva (RF-023 / PU-05)
        public (bool Permitida, string? Motivo) ValidarTransicionEstado(string estadoDestino, bool vueloCompletado = false)
        {
            string origen = (estado ?? string.Empty).Trim().ToUpperInvariant();
            string destino = (estadoDestino ?? string.Empty).Trim().ToUpperInvariant();

            if (origen == "CANCELADA" || origen == "EXPIRADA")
            {
                return (false, $"Una reserva en estado {origen} no puede cambiar al estado {destino}.");
            }

            if (origen == "PENDIENTE")
            {
                if (destino is "CONFIRMADA" or "CANCELADA" or "EXPIRADA")
                    return (true, null);

                return (false, $"Transición no permitida de {origen} a {destino}.");
            }

            if (origen == "CONFIRMADA")
            {
                if (destino != "CANCELADA")
                    return (false, $"Una reserva CONFIRMADA no puede cambiar al estado {destino}.");

                if (TieneCheckInCompletado)
                    return (false, "No se admite la cancelación de reservas con check-in ya completado (RG-14).");

                if (vueloCompletado || (VueloPrincipal != null && VueloPrincipal.estado == "COMPLETADO"))
                    return (false, "No se puede cancelar una reserva cuyo vuelo ya fue completado (RG-14).");

                return (true, null);
            }

            return (false, $"Estado de origen '{origen}' no reconocido.");
        }

        public (bool PuedePagar, string? Error, bool YaPagada, bool Expirada) ValidarElegibilidadPago(DateTime ahoraUtc)
        {
            if (CompraAsociada?.estado == "PAGADA" || CompraAsociada?.PagoAprobado != null)
            {
                return (false, "Esta reserva ya cuenta con un pago aprobado.", true, false);
            }

            bool expiradaAhora = estado == "PENDIENTE" && fechaExpiracion.HasValue && fechaExpiracion.Value < ahoraUtc;
            if (estado != "PENDIENTE" || expiradaAhora)
            {
                return (false, "La reserva ya no es elegible para pago (expirada o cancelada).", false, expiradaAhora);
            }

            return (true, null, false, false);
        }
        //********************************************
    }

    public class ReservaMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Código de reserva")]
        public string? codigoReserva { get; set; }

        [Display(Name = "Titular")]
        [Required]
        public string usuarioId { get; set; } = default!;

        [Display(Name = "Fecha de creación")]
        public DateTime fechaCreacion { get; set; }

        [Display(Name = "Fecha de expiración")]
        public DateTime? fechaExpiracion { get; set; }

        [Display(Name = "Estado")]
        [Required]
        public string estado { get; set; } = default!;
    }
}
//********************************************
