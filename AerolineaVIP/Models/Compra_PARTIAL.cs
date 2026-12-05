//********************************************
// Clase parcial, lógica de pago simulado (DP-05/DP-06) y Metadata: Compra
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson;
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

        //********************************************
        // Lógica de negocio de compra, idempotencia y comprobantes académicos en el Modelo (DP-04..DP-06, RF-026..034, PU-06, CP-017, CP-018, CP-028)
        public static Compra CrearNuevaCompra(int siguienteIdSql, string reservaId, decimal importeServidor, DateTime ahoraUtc)
        {
            return new Compra
            {
                _id = ObjectId.GenerateNewId().ToString(),
                idSql = siguienteIdSql,
                reservaId = reservaId,
                fechaCompra = ahoraUtc,
                importe = importeServidor,
                moneda = "USD",
                estado = "PENDIENTE",
                claveIdempotencia = Guid.NewGuid().ToString(),
                pagos = new List<PagoEmb>(),
                comprobantes = new List<ComprobanteEmb>()
            };
        }

        public (bool Exito, bool Aprobado, bool Duplicado, string? Error, PagoEmb? PagoRegistrado) ProcesarIntentoPagoSimulado(
            Reserva reserva,
            Compra formPago,
            int siguientePagoIdSql,
            int siguienteComprobanteIdSql,
            DateTime ahoraUtc)
        {
            if (estado == "PAGADA" || PagoAprobado != null)
            {
                return (false, false, true, "Esta reserva ya cuenta con un pago aprobado.", null);
            }

            var validacion = formPago.ValidarPagoSimulado();
            if (!validacion.Valido)
            {
                return (false, false, false, validacion.Error, null);
            }

            pagos ??= new List<PagoEmb>();
            comprobantes ??= new List<ComprobanteEmb>();

            int intentoNum = pagos.Count + 1;
            var pago = new PagoEmb
            {
                idSql = siguientePagoIdSql,
                fechaPago = ahoraUtc,
                importe = reserva.TotalReserva > 0 ? reserva.TotalReserva : importe,
                estado = validacion.EsRechazadoSimulado ? "RECHAZADO" : "APROBADO",
                metodoPago = formPago.metodoPagoForm!,
                marcaTarjeta = formPago.marcaTarjetaForm!,
                ultimosCuatroDigitos = validacion.UltimosCuatro,
                nombreTitular = ValidadorEcuador.NormalizarNombrePropio(formPago.nombreTitularForm).ToUpperInvariant(),
                codigoOperacion = $"SIM-{reserva.codigoReserva}-{intentoNum:D2}",
                esSimulado = true,
                mensajeResultado = validacion.EsRechazadoSimulado
                    ? "El pago fue rechazado por la entidad emisora. Verifique su tarjeta e intente nuevamente."
                    : "Pago simulado aprobado satisfactoriamente."
            };

            pagos.Add(pago);

            if (validacion.EsRechazadoSimulado)
            {
                estado = "PENDIENTE";
                return (true, false, false, "Pago simulado RECHAZADO (terminación 0000). La reserva permanece PENDIENTE; puede reintentar con otra tarjeta ficticia.", pago);
            }

            estado = "PAGADA";
            comprobantes.Add(new ComprobanteEmb
            {
                idSql = siguienteComprobanteIdSql,
                tipo = "CONFIRMACION",
                numero = $"CNF-{siguienteComprobanteIdSql:D6}",
                fechaEmision = ahoraUtc,
                estado = "EMITIDO"
            });
            comprobantes.Add(new ComprobanteEmb
            {
                idSql = siguienteComprobanteIdSql + 1,
                tipo = "FACTURA",
                numero = $"ACAD-{siguienteComprobanteIdSql + 1:D6}",
                fechaEmision = ahoraUtc,
                estado = "EMITIDO"
            });

            return (true, true, false, null, pago);
        }
        //********************************************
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
        [Required(ErrorMessage = "Ingrese el número de tarjeta ficticia.")]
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
