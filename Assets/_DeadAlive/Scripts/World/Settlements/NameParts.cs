using UnityEngine;

namespace DeadAlive.World
{
    [CreateAssetMenu(menuName = "Dead Alive/World/Name Parts", fileName = "NameParts")]
    public class NameParts : ScriptableObject
    {
        public string[] prefixes =
        {
            "Mill", "Cedar", "Har", "Pine", "Ash", "Kess", "Oak", "Elm", "Birch", "Stone", "Iron", "Copper", "Red", "Black", "White", "Green",
            "Wolf", "Bear", "Fox", "Raven", "Hawk", "Deer", "Elk", "Willow", "Maple", "Thorn", "Brook", "Clear", "Cold", "Silver", "Gold",
            "North", "South", "East", "West", "Hollow", "Rock", "Sand", "Salt", "Coal", "Mud", "Lake", "River", "Hill", "Glen", "Fair", "Grey"
        };
        public string[] suffixes =
        {
            "brook", "ford", "field", "ton", "ville", "wood", "ridge", "dale", "haven", "port", "stead", "bury", "burg", "crest", "falls",
            "creek", "hollow", "springs", "vale", "moor", "wick", "mouth", "gate", "view", "point", "rock", "hill", "water", "bridge", "mill"
        };
        public string[] farmSurnames =
        {
            "Miller", "Kowalski", "Hansen", "O'Brien", "Novak", "Fischer", "Larsen", "Doyle", "Becker", "Petrov", "Walsh", "Keller", "Dvorak",
            "Moreau", "Jensen", "Brandt", "Horvat", "Lindqvist", "Sokol", "Reyes", "Baker", "Carter", "Hughes", "Price", "Weber", "Krause"
        };
        public string[] remoteNames = { "Cabin", "Lookout", "Camp", "Hunting Stand", "Ranger Post", "Shack", "Hideout", "Lodge" };
    }
}
