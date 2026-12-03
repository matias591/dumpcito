import Foundation

/// The selectable character looks. The raw value is what gets persisted.
public enum BuddySkin: String, CaseIterable, Sendable, Identifiable {
    case jelly, pixel, pocket, dumpling, orca

    public var id: String { rawValue }

    public var displayName: String {
        switch self {
        case .jelly: "Jelly"
        case .pixel: "Pixel"
        case .pocket: "Pocket"
        case .dumpling: "Dumpling"
        case .orca: "Orca"
        }
    }

    public var tagline: String {
        switch self {
        case .jelly: "A glossy aurora blob that squishes and glows."
        case .pixel: "An 8-bit mascot with an antenna LED."
        case .pocket: "A pocket handheld with an LCD face."
        case .dumpling: "A pan-fried gyoza that steams when needed."
        case .orca: "A plush orca that sprays and waves."
        }
    }
}
