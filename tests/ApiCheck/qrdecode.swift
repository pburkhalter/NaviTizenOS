// Decodes the QR codes in a PNG with macOS Core Image (tests/ApiCheck checks Navi's own encoder with it).
import CoreImage
import Foundation

let url = URL(fileURLWithPath: CommandLine.arguments[1])
guard let img = CIImage(contentsOf: url) else { print("ERROR: cannot load"); exit(2) }
let det = CIDetector(ofType: CIDetectorTypeQRCode, context: nil, options: [CIDetectorAccuracy: CIDetectorAccuracyHigh])!
for f in det.features(in: img) {
    if let q = f as? CIQRCodeFeature { print(q.messageString ?? "") }
}
