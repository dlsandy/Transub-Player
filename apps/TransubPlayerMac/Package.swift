// swift-tools-version: 5.9
import PackageDescription

let homebrew = "/opt/homebrew"

let package = Package(
    name: "TransubPlayerMac",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .executable(name: "TransubPlayerMac", targets: ["TransubPlayerMac"])
    ],
    targets: [
        .target(
            name: "CMpv",
            path: "Sources/CMpv",
            publicHeadersPath: "include",
            cSettings: [
                .unsafeFlags(["-I\(homebrew)/include"], .when(platforms: [.macOS]))
            ],
            linkerSettings: [
                .linkedLibrary("mpv"),
                .unsafeFlags(["-L\(homebrew)/lib"], .when(platforms: [.macOS]))
            ]
        ),
        .target(
            name: "SafeWindowGeometry",
            path: "Sources/SafeWindowGeometry",
            publicHeadersPath: "include",
            linkerSettings: [
                .linkedFramework("AppKit")
            ]
        ),
        .executableTarget(
            name: "TransubPlayerMac",
            dependencies: ["CMpv", "SafeWindowGeometry"],
            path: "Sources/TransubPlayerMac",
            resources: [
                .process("Resources")
            ],
            cSettings: [
                .define("GL_SILENCE_DEPRECATION")
            ],
            linkerSettings: [
                .linkedLibrary("mpv"),
                .unsafeFlags(["-L\(homebrew)/lib"], .when(platforms: [.macOS]))
            ]
        )
    ]
)
