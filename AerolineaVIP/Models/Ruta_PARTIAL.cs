//********************************************
// Clase parcial y Metadata: Ruta
//********************************************
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(RutaMetadata))]
    public partial class Ruta
    {
        private static readonly string[] DiasNombre = { "", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado", "Domingo" };

        // Campos de formulario (no se guardan en MongoDB)
        [BsonIgnore]
        public string? origenAeropuertoId { get; set; }

        [BsonIgnore]
        public string? destinoAeropuertoId { get; set; }

        [BsonIgnore]
        public int? nuevaFrecuenciaDia { get; set; }

        [BsonIgnore]
        public string? nuevaFrecuenciaSalida { get; set; }

        [BsonIgnore]
        public string? nuevaFrecuenciaLlegada { get; set; }

        // Propiedades calculadas de negocio
        [BsonIgnore, ValidateNever]
        public string RutaTexto => origen != null && destino != null
            ? $"{origen.codigoIATA} → {destino.codigoIATA}"
            : string.Empty;

        [BsonIgnore, ValidateNever]
        public string TarifaTexto => "$ " + tarifaReferencial.ToString("N2", CultureInfo.InvariantCulture);

        [BsonIgnore, ValidateNever]
        public string DiasOperacionTexto
        {
            get
            {
                if (frecuencias == null || frecuencias.Count == 0) return "Sin frecuencias";
                var dias = frecuencias
                    .Where(f => f.activa && f.diaSemana >= 1 && f.diaSemana <= 7)
                    .Select(f => f.diaSemana)
                    .Distinct()
                    .OrderBy(d => d)
                    .Select(d => DiasNombre[d]);
                return string.Join(", ", dias);
            }
        }

        [BsonIgnore, ValidateNever]
        public string HorariosResumenTexto
        {
            get
            {
                if (frecuencias == null || frecuencias.Count == 0) return "—";
                var horas = frecuencias
                    .Where(f => f.activa && !string.IsNullOrEmpty(f.horaSalida))
                    .Select(f => f.horaSalida.Length >= 5 ? f.horaSalida.Substring(0, 5) : f.horaSalida)
                    .Distinct()
                    .OrderBy(h => h);
                return string.Join(" · ", horas);
            }
        }

        public static string NombreDia(int diaSemana)
        {
            return diaSemana >= 1 && diaSemana <= 7 ? DiasNombre[diaSemana] : "";
        }
    }

    public class RutaMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [ValidateNever]
        public AeropuertoResumen origen { get; set; } = default!;

        [ValidateNever]
        public AeropuertoResumen destino { get; set; } = default!;

        [Display(Name = "Tarifa referencial (USD)")]
        [Required(ErrorMessage = "La tarifa referencial es obligatoria.")]
        [Range(50, 10000, ErrorMessage = "La tarifa debe estar entre $50 y $10,000.")]
        public decimal tarifaReferencial { get; set; }

        [Display(Name = "Ruta activa")]
        public bool activa { get; set; }

        [ValidateNever]
        public List<FrecuenciaRuta> frecuencias { get; set; } = new();

        [Display(Name = "Aeropuerto de origen")]
        [Required(ErrorMessage = "Seleccione el aeropuerto de origen.")]
        public string? origenAeropuertoId { get; set; }

        [Display(Name = "Aeropuerto de destino")]
        [Required(ErrorMessage = "Seleccione el aeropuerto de destino.")]
        public string? destinoAeropuertoId { get; set; }
    }
}
//********************************************
