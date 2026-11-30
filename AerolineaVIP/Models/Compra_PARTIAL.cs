//********************************************
// Clase parcial, lógica de pago simulado (DP-05/DP-06) y Metadata: Compra
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(CompraMetadata))]
    public partial class Compra
    {
        // Campos temporales del formulario de pago simulado (JAMÁS se guardan en MongoDB — PCI-DSS DP-06)
        [BsonIgnore]
        public string? metodoPagoForm { get; set; }

        [BsonIgnore]
        public string? marcaTarjetaForm { get; set; }

        [BsonIgnore]
        public string? nombreTitularForm { get; set; }

        [BsonIgnore]
        public string? numeroTarjetaForm { get; set; }

        [BsonIgnore]
        public string? mesVencimientoForm { get; set; }

        [BsonIgnore]
        public string? anioVencimientoForm { get; set; }

        [BsonIgnore]
        public string? cvvForm { get; set; }

        // Propiedades calculadas de negocio (DP-05 desglose demostrativo IVA 15%)
        [BsonIgnore, ValidateNever]
        public decimal SubtotalSinIva => Math.Round(importe / 1.15m, 2);

        [BsonIgnore, ValidateNever]
        public decimal ValorIva15 => Math.Round(importe - SubtotalSinIva, 2);

        [BsonIgnore, ValidateNever]
        public string ImporteTexto => "$ " + importe.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string FechaCompraTexto => fechaCompra.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public PagoEmb? PagoAprobado => pagos?.FirstOrDefault(p => p.estado == "APROBADO");

        [BsonIgnore, ValidateNever]
        public ComprobanteEmb? FacturaAcademica => comprobantes?.FirstOrDefault(c => c.tipo == "FACTURA" && c.estado == "EMITIDO");

        [BsonIgnore, ValidateNever]
        public ComprobanteEmb? ConfirmacionEmitida => comprobantes?.FirstOrDefault(c => c.tipo == "CONFIRMACION" && c.estado == "EMITIDO");

        // Valida datos de tarjeta simulada y determina aprobación o rechazo (terminación 0000 = RECHAZADO)
        public (bool Valido, string? Error, bool EsRechazadoSimulado, string UltimosCuatro) ValidarPagoSimulado()
        {
            if (string.IsNullOrWhiteSpace(metodoPagoForm))
                return (false, "Seleccione un método de pago.", false, string.Empty);

            if (string.IsNullOrWhiteSpace(marcaTarjetaForm))
                return (false, "Seleccione la marca de la tarjeta.", false, string.Empty);

            if (!ValidadorEcuador.ValidarTitularTarjeta(nombreTitularForm ?? string.Empty))
                return (false, "Ingrese nombre y apellido del titular de la tarjeta (solo letras).", false, string.Empty);

            if (!ValidadorEcuador.ValidarTarjetaDigitosMinimos(numeroTarjetaForm ?? string.Empty, marcaTarjetaForm))
                return (false, "El número de tarjeta no cumple la longitud mínima esperada para la marca seleccionada.", false, string.Empty);

            if (!ValidadorEcuador.ValidarVencimientoTarjeta(mesVencimientoForm ?? string.Empty, anioVencimientoForm ?? string.Empty))
                return (false, "La fecha de vencimiento de la tarjeta es inválida o está expirada.", false, string.Empty);

            if (!ValidadorEcuador.ValidarCvv(cvvForm ?? string.Empty, marcaTarjetaForm))
                return (false, "El código CVV debe tener 4 dígitos para AMEX o 3 dígitos para las demás marcas.", false, string.Empty);

            string soloDigitos = Regex.Replace(numeroTarjetaForm ?? string.Empty, @"\D", "");
            string ultimosCuatro = soloDigitos.Length >= 4 ? soloDigitos.Substring(soloDigitos.Length - 4) : "0000";
            bool rechazado = ultimosCuatro == "0000";

            return (true, null, rechazado, ultimosCuatro);
        }
    }

    public class CompraMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [ValidateNever]
        public string reservaId { get; set; } = default!;

        [ValidateNever]
        public string moneda { get; set; } = "USD";

        [ValidateNever]
        public string estado { get; set; } = default!;

        [ValidateNever]
        public string claveIdempotencia { get; set; } = default!;

        [Display(Name = "Método de pago")]
        [Required(ErrorMessage = "Seleccione un método de pago.")]
        public string? metodoPagoForm { get; set; }

        [Display(Name = "Marca de tarjeta")]
        [Required(ErrorMessage = "Seleccione la marca de la tarjeta.")]
        public string? marcaTarjetaForm { get; set; }

        [Display(Name = "Nombre del titular")]
        [Required(ErrorMessage = "Ingrese el nombre completo del titular.")]
        [StringLength(50, MinimumLength = 5)]
        public string? nombreTitularForm { get; set; }

        [Display(Name = "Número de tarjeta")]
        [Required(ErrorMessage = "Ingrese el número de tarjeta.")]
        [StringLength(23, MinimumLength = 14, ErrorMessage = "El número de tarjeta debe tener entre 14 y 19 dígitos.")]
        public string? numeroTarjetaForm { get; set; }

        [Display(Name = "Mes de vencimiento")]
        [Required(ErrorMessage = "Seleccione el mes.")]
        public string? mesVencimientoForm { get; set; }

        [Display(Name = "Año de vencimiento")]
        [Required(ErrorMessage = "Seleccione el año.")]
        public string? anioVencimientoForm { get; set; }

        [Display(Name = "CVV")]
        [Required(ErrorMessage = "Ingrese el código de seguridad CVV.")]
        public string? cvvForm { get; set; }
    }
}
//********************************************
