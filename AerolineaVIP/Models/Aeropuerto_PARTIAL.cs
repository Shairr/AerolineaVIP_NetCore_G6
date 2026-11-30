//********************************************
// Clase parcial y Metadata: Aeropuerto
//********************************************
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(AeropuertoMetadata))]
    public partial class Aeropuerto
    {
        [BsonIgnore, ValidateNever]
        public string EtiquetaCompleta => $"{localidad} ({codigoIATA}) - {nombre}";

        [BsonIgnore, ValidateNever]
        public string EstadoTexto => activo ? "Activo" : "Inactivo";

        public AeropuertoResumen ComoResumen()
        {
            return new AeropuertoResumen
            {
                aeropuertoId = _id,
                codigoIATA = codigoIATA,
                nombre = nombre,
                localidad = localidad
            };
        }
    }

    public class AeropuertoMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Código IATA")]
        [Required(ErrorMessage = "El código IATA es obligatorio.")]
        [StringLength(3, MinimumLength = 3, ErrorMessage = "El código IATA debe tener exactamente 3 letras.")]
        [RegularExpression(@"^[A-Za-z]{3}$", ErrorMessage = "El código IATA debe contener solo 3 letras.")]
        public string codigoIATA { get; set; } = default!;

        [Display(Name = "Nombre del aeropuerto")]
        [Required(ErrorMessage = "El nombre del aeropuerto es obligatorio.")]
        [StringLength(150, MinimumLength = 3, ErrorMessage = "El nombre debe tener entre 3 y 150 caracteres.")]
        public string nombre { get; set; } = default!;

        [Display(Name = "Ciudad / Localidad")]
        [Required(ErrorMessage = "La localidad es obligatoria.")]
        [StringLength(80, MinimumLength = 2, ErrorMessage = "La localidad debe tener entre 2 y 80 caracteres.")]
        public string localidad { get; set; } = default!;

        [Display(Name = "Activo")]
        public bool activo { get; set; }
    }
}
//********************************************
