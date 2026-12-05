//********************************************
// Clase parcial y Metadata: Aeronave (Embraer Phenom 300E - 7 asientos)
//********************************************
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using MongoDB.Bson.Serialization.Attributes;

namespace AerolineaVIP.Models
{
    [ModelMetadataType(typeof(AeronaveMetadata))]
    public partial class Aeronave
    {
        // Campos auxiliares para formularios Create/Edit (no se guardan en MongoDB)
        [BsonIgnore]
        public string? fabricanteForm { get; set; }

        [BsonIgnore]
        public string? modeloNombreForm { get; set; }

        [BsonIgnore]
        public int capacidadAsientosForm { get; set; } = 7;

        // Propiedades calculadas de negocio
        [BsonIgnore, ValidateNever]
        public string ModeloCompleto => modelo == null ? "Embraer Phenom 300E" : $"{modelo.fabricante} {modelo.nombre}";

        [BsonIgnore, ValidateNever]
        public int Capacidad => modelo?.capacidadAsientos ?? 7;

        [BsonIgnore, ValidateNever]
        public string ClaseEstado => estado == "DISPONIBLE" ? "bg-success" : "bg-danger";

        [BsonIgnore, ValidateNever]
        public string EstadoLegible => estado == "DISPONIBLE" ? "Disponible" : "No disponible";

        [BsonIgnore, ValidateNever]
        public int TotalVuelosAsignados { get; set; }

        // Configura los 7 asientos oficiales del Embraer Phenom 300E (DP-11 / RT-01)
        public static List<AsientoAeronave> GenerarAsientosPhenom300E()
        {
            return new List<AsientoAeronave>
            {
                new AsientoAeronave { numeroAsiento = 1, codigo = "1D", fila = 1, lado = "D", ubicacion = "Fila 1, lado derecho, ventanilla (junto a la cabina de mando)" },
                new AsientoAeronave { numeroAsiento = 2, codigo = "2D", fila = 2, lado = "D", ubicacion = "Fila 2, lado derecho, ventanilla" },
                new AsientoAeronave { numeroAsiento = 3, codigo = "2I", fila = 2, lado = "I", ubicacion = "Fila 2, lado izquierdo, ventanilla (después de la puerta)" },
                new AsientoAeronave { numeroAsiento = 4, codigo = "3D", fila = 3, lado = "D", ubicacion = "Fila 3, lado derecho, ventanilla" },
                new AsientoAeronave { numeroAsiento = 5, codigo = "3I", fila = 3, lado = "I", ubicacion = "Fila 3, lado izquierdo, ventanilla" },
                new AsientoAeronave { numeroAsiento = 6, codigo = "4D", fila = 4, lado = "D", ubicacion = "Fila 4, lado derecho, ventanilla (junto al baño)" },
                new AsientoAeronave { numeroAsiento = 7, codigo = "4I", fila = 4, lado = "I", ubicacion = "Fila 4, lado izquierdo, ventanilla" }
            };
        }

        public static string MapearNumeroACodigo(int numeroAsiento)
        {
            return numeroAsiento switch
            {
                1 => "1D",
                2 => "2D",
                3 => "2I",
                4 => "3D",
                5 => "3I",
                6 => "4D",
                7 => "4I",
                _ => numeroAsiento.ToString()
            };
        }

        public static int MapearCodigoANumero(string codigo)
        {
            return (codigo ?? string.Empty).Trim().ToUpperInvariant() switch
            {
                "1D" => 1,
                "2D" => 2,
                "2I" => 3,
                "3D" => 4,
                "3I" => 5,
                "4D" => 6,
                "4I" => 7,
                _ => 0
            };
        }

        //********************************************
        // Reglas de negocio de flota (RT-01 / DP-02 / DP-11 / PU-01 / PU-04)
        public static bool EsCodigoAsientoValido(string? codigo)
        {
            return !string.IsNullOrWhiteSpace(codigo) && MapearCodigoANumero(codigo) > 0;
        }

        public string? ValidarCapacidadPhenom300E()
        {
            if (capacidadAsientosForm != 7)
            {
                return "La capacidad de cada aeronave Embraer Phenom 300E es exactamente de 7 asientos.";
            }
            return null;
        }

        public bool EstaDisponibleParaVuelo()
        {
            return string.Equals(estado, "DISPONIBLE", StringComparison.OrdinalIgnoreCase);
        }
        //********************************************
    }

    public class AeronaveMetadata
    {
        [Key]
        [ValidateNever]
        public string _id { get; set; } = default!;

        [Display(Name = "Matrícula")]
        [Required(ErrorMessage = "La matrícula es obligatoria.")]
        [StringLength(20, MinimumLength = 3, ErrorMessage = "La matrícula debe tener entre 3 y 20 caracteres.")]
        public string matricula { get; set; } = default!;

        [Display(Name = "Estado operativo")]
        [Required(ErrorMessage = "El estado operativo es obligatorio.")]
        public string estado { get; set; } = default!;

        [ValidateNever]
        public ModeloAeronave modelo { get; set; } = default!;

        [ValidateNever]
        public List<AsientoAeronave> asientos { get; set; } = new();

        [Display(Name = "Fabricante")]
        [Required(ErrorMessage = "El fabricante es obligatorio.")]
        [StringLength(60)]
        public string? fabricanteForm { get; set; }

        [Display(Name = "Modelo")]
        [Required(ErrorMessage = "El nombre del modelo es obligatorio.")]
        [StringLength(60)]
        public string? modeloNombreForm { get; set; }

        [Display(Name = "Capacidad máxima (asientos)")]
        [Range(1, 7, ErrorMessage = "La capacidad máxima de la aeronave es de 7 asientos.")]
        public int capacidadAsientosForm { get; set; }
    }
}
//********************************************
