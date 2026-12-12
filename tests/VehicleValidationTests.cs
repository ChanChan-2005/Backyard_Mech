using Backyard_Mech.Services;

static void Check(bool value, string name)
{
    if (!value) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

const string vin = "1HGCM82633A004352";
bool Valid(string make = "Mercedes-Benz", string model = "F-150 (Sport)", string year = "2026",
    string? color = "Dark Blue", string plate = "AB-00123", string candidateVin = vin, int? odometer = null) =>
    !VehicleInputRules.Validate(make, model, year, color, plate, candidateVin, odometer).Any();

Check(VehicleInputRules.ValidVin(vin), "valid VIN checksum");
Check(Valid(), "valid standard vehicle and unknown odometer");
Check(Valid(odometer: 9999999), "maximum odometer");
Check(VehicleInputRules.NormalizePlate("  ab  0012  ") == "AB 0012", "plate normalization preserves zeros");
Check(VehicleInputRules.NormalizeVin(vin.ToLowerInvariant()) == vin, "VIN uppercase normalization");
Check(!Valid(make: new string('X', 51)), "excessive make length");
Check(!Valid(model: new string('X', 51)), "excessive model length");
Check(!Valid(year: "02026"), "year requires exactly four digits");
Check(!Valid(year: (DateTime.Now.Year + 2).ToString()), "future year rejected");
Check(!Valid(color: "Blue2"), "color rejects digits");
Check(!Valid(plate: "ABC-123456"), "plate rejects excessive normalized characters");
Check(!Valid(candidateVin: "1HGCM82633A004353"), "VIN checksum rejects alteration");
Check(!Valid(candidateVin: "1HGCM82633A00435I"), "VIN rejects I/O/Q");
Check(!Valid(odometer: -1), "negative odometer rejected");
Check(!Valid(odometer: 10000000), "eight digit odometer rejected");
