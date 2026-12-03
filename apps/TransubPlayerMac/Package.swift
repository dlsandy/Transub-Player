// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "TransubPlayerMac",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .executable(name: "TransubPlayerMac", targets: ["TransubPlayerMac"])
    ],
    targets: [
        .executableTarget(
            name: "TransubPlayerMac",
            path: "Sources/TransubPlayerMac"
        )
    ]
)
