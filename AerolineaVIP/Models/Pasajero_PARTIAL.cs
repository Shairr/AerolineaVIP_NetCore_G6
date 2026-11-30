//********************************************
// Clase parcial, lógica de negocio y Metadata: Pasajero
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(PasajeroMetadata))]
    public partial class Pasajero
    {
        // Campo de formulario para elegir tipoDocumento (no se guarda en MongoDB)
        [BsonIgnore]
        public string? tipoDocumentoCodigo { get; set; }

        [BsonIgnore, ValidateNever]
        public string NombreCompleto => $"{nombres} {apellidos}".Trim();

        [BsonIgnore, ValidateNever]
        public string DocumentoTexto => tipoDocumento != null
            ? $"{tipoDocumento.codigo}: {numeroDocumento}"
            : numeroDocumento;

        [BsonIgnore, ValidateNever]
        public string FechaNacimientoTexto => fechaNacimiento.HasValue
            ? fechaNacimiento.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
            : "No registrada";

        [BsonIgnore, ValidateNever]
        public string FechaRegistroTexto => fechaRegistro.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

        // Regla de negocio: normalización y validación de documento ecuatoriano / pasaporte
        public string? ValidarReglasNegocio()
        {
            string tipo = (tipoDocumentoCodigo ?? tipoDocumento?.codigo ?? "CEDULA").Trim().ToUpperInvariant();
            numeroDocumento = ValidadorEcuador.NormalizarDocumento(numeroDocumento);
            nombres = ValidadorEcuador.NormalizarNombrePropio(nombres);
            apellidos = ValidadorEcuador.NormalizarNombrePropio(apellidos);

            if (!ValidadorEcuador.ValidarNombreApellido(nombres, 50))
                return "Los nombres deben contener únicamente letras (entre 2 y 50 caracteres).";

            if (!ValidadorEcuador.ValidarNombreApellido(apellidos, 50))
                return "Los apellidos deben contener únicamente letras (entre 2 y 50 caracteres).";

            if (tipo == "CEDULA" && !ValidadorEcuador.ValidarCedula(numeroDocumento))
                return "La cédula ecuatoriana ingresada no es válida (verificación módulo 10).";

            if (tipo == "PASAPORTE" && !ValidadorEcuador.ValidarPasaporte(numeroDocumento))
                return "El pasaporte debe tener entre 6 y 15 caracteres alfanuméricos.";

            if (!string.IsNullOrWhiteSpace(correo))
            {
                correo = ValidadorEcuador.NormalizarEmail(correo);
                if (!ValidadorEcuador.ValidarEmail(correo))
                    return "El formato del correo electrónico no es válido.";
            }

            if (!string.IsNullOrWhiteSpace(telefono))
            {
                telefono = ValidadorEcuador.NormalizarTelefono(telefono);
                if (!ValidadorEcuador.ValidarTelefonoEcuador(telefono))
                    return "El teléfono debe ser un número celular ecuatoriano válido (09xxxxxxxx).";
            }

            if (fechaNacimiento.HasValue)
            {
                if (!ValidadorEcuador.ValidarFechaNacimiento(fechaNacimiento, out var errorFecha, out _))
                    return errorFecha;
            }

            return null;
        }
    }

    public class PasajeroMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [ValidateNever]
        public TipoDocumentoEmb tipoDocumento { get; set; } = default!;

        [Display(Name = "Tipo de documento")]
        [Required(ErrorMessage = "Seleccione el tipo de documento.")]
        public string? tipoDocumentoCodigo { get; set; }

        [Display(Name = "Número de documento")]
        [Required(ErrorMessage = "El número de documento es obligatorio.")]
        [StringLength(15, MinimumLength = 5, ErrorMessage = "El documento debe tener entre 5 y 15 caracteres.")]
        public string numeroDocumento { get; set; } = default!;

        [Display(Name = "Nombres")]
        [Required(ErrorMessage = "Los nombres son obligatorios.")]
        [StringLength(50, MinimumLength = 2, ErrorMessage = "Los nombres deben tener entre 2 y 50 caracteres.")]
        public string nombres { get; set; } = default!;

        [Display(Name = "Apellidos")]
        [Required(ErrorMessage = "Los apellidos son obligatorios.")]
        [StringLength(50, MinimumLength = 2, ErrorMessage = "Los apellidos deben tener entre 2 y 50 caracteres.")]
        public string apellidos { get; set; } = default!;

        [Display(Name = "Fecha de nacimiento")]
        [DataType(DataType.Date)]
        public DateTime? fechaNacimiento { get; set; }

        [Display(Name = "Correo electrónico")]
        [EmailAddress(ErrorMessage = "Ingrese un correo electrónico válido.")]
        [StringLength(100)]
        public string? correo { get; set; }

        [Display(Name = "Teléfono celular")]
        [StringLength(10, ErrorMessage = "El teléfono celular debe tener máximo 10 dígitos.")]
        public string? telefono { get; set; }

        [Display(Name = "Fecha de registro")]
        [ValidateNever]
        public DateTime fechaRegistro { get; set; }
    }
}
//********************************************
