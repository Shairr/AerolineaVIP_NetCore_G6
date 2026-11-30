//********************************************
// Utilidades de normalización y validación ecuatoriana en Models/
//********************************************
using System.Globalization;
using System.Text.RegularExpressions;

namespace AerolineaVIP.Models
{
    public static class ValidadorEcuador
    {
        public static string NormalizarEspacios(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
            return Regex.Replace(texto.Trim(), @"\s+", " ");
        }

        public static string NormalizarNombrePropio(string? texto)
        {
            string limpio = NormalizarEspacios(texto);
            if (string.IsNullOrEmpty(limpio)) return string.Empty;

            TextInfo textInfo = new CultureInfo("es-EC", false).TextInfo;
            return textInfo.ToTitleCase(limpio.ToLowerInvariant());
        }

        public static string NormalizarEmail(string? email)
        {
            if (string.IsNullOrWhiteSpace(email)) return string.Empty;
            return email.Trim().ToLowerInvariant().Replace(" ", "");
        }

        public static string NormalizarDocumento(string? doc)
        {
            if (string.IsNullOrWhiteSpace(doc)) return string.Empty;
            return Regex.Replace(doc.Trim().ToUpperInvariant(), @"[\s\-]", "");
        }

        public static string NormalizarTelefono(string? tel)
        {
            if (string.IsNullOrWhiteSpace(tel)) return string.Empty;
            string soloDigitos = Regex.Replace(tel.Trim(), @"\D", "");

            if (soloDigitos.StartsWith("593") && soloDigitos.Length == 12)
            {
                soloDigitos = "0" + soloDigitos.Substring(3);
            }

            return soloDigitos;
        }

        public static bool ValidarCedula(string? cedula)
        {
            string clean = NormalizarDocumento(cedula);
            if (string.IsNullOrEmpty(clean) || clean.Length != 10 || !Regex.IsMatch(clean, @"^\d{10}$"))
                return false;

            if (clean.Distinct().Count() == 1 || clean == "1111111111")
                return false;

            int provincia = int.Parse(clean.Substring(0, 2));
            if (!((provincia >= 1 && provincia <= 24) || provincia == 30))
                return false;

            int tercerDigito = int.Parse(clean.Substring(2, 1));
            if (tercerDigito >= 6)
                return false;

            int[] coeficientes = { 2, 1, 2, 1, 2, 1, 2, 1, 2 };
            int suma = 0;

            for (int i = 0; i < 9; i++)
            {
                int valor = (clean[i] - '0') * coeficientes[i];
                if (valor >= 10) valor -= 9;
                suma += valor;
            }

            int digitoVerificador = clean[9] - '0';
            int residuo = suma % 10;
            int esperado = residuo == 0 ? 0 : 10 - residuo;

            return digitoVerificador == esperado;
        }

        public static bool ValidarPasaporte(string? pasaporte)
        {
            string clean = NormalizarDocumento(pasaporte);
            return !string.IsNullOrEmpty(clean) && Regex.IsMatch(clean, @"^[A-Z0-9]{6,15}$");
        }

        public static bool ValidarTelefonoEcuador(string? telefono)
        {
            string clean = NormalizarTelefono(telefono);
            return !string.IsNullOrEmpty(clean) && Regex.IsMatch(clean, @"^09\d{8}$");
        }

        public static bool ValidarNombreApellido(string? texto, int maxLength = 50)
        {
            string clean = NormalizarEspacios(texto);
            if (string.IsNullOrEmpty(clean) || clean.Length < 2 || clean.Length > maxLength)
                return false;

            return Regex.IsMatch(clean, @"^[a-zA-ZáéíóúÁÉÍÓÚñÑüÜ\s\']+$");
        }

        public static bool ValidarEmail(string? email)
        {
            string clean = NormalizarEmail(email);
            if (string.IsNullOrEmpty(clean) || clean.Contains(" ") || clean.Length > 100)
                return false;

            return Regex.IsMatch(clean, @"^[a-z0-9._%+-]+@[a-z0-9.-]+\.[a-z]{2,}$");
        }

        public static bool ValidarFechaNacimiento(DateTime? fecha, out string? error, out string categoriaEdad)
        {
            error = null;
            categoriaEdad = "Adulto";

            if (!fecha.HasValue)
            {
                error = "La fecha de nacimiento es obligatoria.";
                return false;
            }

            DateTime fechaVal = fecha.Value.Date;
            DateTime hoy = DateTime.Today;

            if (fechaVal > hoy)
            {
                error = "La fecha de nacimiento no puede ser futura.";
                return false;
            }

            int edad = hoy.Year - fechaVal.Year;
            if (fechaVal.Date > hoy.AddYears(-edad)) edad--;

            if (edad > 110)
            {
                error = "La edad del pasajero no puede exceder los 110 años.";
                return false;
            }

            categoriaEdad = edad <= 10 ? "Infante (0-10 años)" : edad <= 17 ? "Menor (11-17 años)" : "Adulto (18+ años)";
            return true;
        }

        public static bool ValidarTitularTarjeta(string? titular)
        {
            string clean = NormalizarEspacios(titular);
            if (string.IsNullOrEmpty(clean) || clean.Length < 5 || clean.Length > 50)
                return false;

            if (!Regex.IsMatch(clean, @"^[a-zA-ZáéíóúÁÉÍÓÚñÑüÜ\s\']+$"))
                return false;

            return clean.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
        }

        public static bool ValidarTarjetaDigitosMinimos(string? numeroTarjeta, string? marcaEsperada = null)
        {
            if (string.IsNullOrWhiteSpace(numeroTarjeta)) return false;
            string clean = Regex.Replace(numeroTarjeta, @"\D", "");

            int minDigitos = (!string.IsNullOrWhiteSpace(marcaEsperada) && marcaEsperada.Trim().ToUpperInvariant().Contains("DINERS")) ? 14 : 15;
            return clean.Length >= minDigitos && clean.Length <= 19;
        }

        public static bool ValidarVencimientoTarjeta(string? mesStr, string? anioStr)
        {
            if (string.IsNullOrWhiteSpace(mesStr) || string.IsNullOrWhiteSpace(anioStr)) return false;
            if (!int.TryParse(mesStr, out int mes) || mes < 1 || mes > 12) return false;
            if (!int.TryParse(anioStr, out int anio)) return false;

            if (anio < 100) anio += 2000;

            DateTime hoy = DateTime.Today;
            if (anio < hoy.Year) return false;
            if (anio == hoy.Year && mes < hoy.Month) return false;
            if (anio > hoy.Year + 15) return false;

            return true;
        }

        public static bool ValidarCvv(string? cvv, string? marca)
        {
            if (string.IsNullOrWhiteSpace(cvv)) return false;
            string clean = cvv.Trim();
            bool esAmex = !string.IsNullOrEmpty(marca) && (marca.Equals("AMEX", StringComparison.OrdinalIgnoreCase) || marca.Contains("AMERICAN", StringComparison.OrdinalIgnoreCase));
            int longitudEsperada = esAmex ? 4 : 3;
            return clean.Length == longitudEsperada && Regex.IsMatch(clean, @"^\d+$");
        }
    }
}
//********************************************
