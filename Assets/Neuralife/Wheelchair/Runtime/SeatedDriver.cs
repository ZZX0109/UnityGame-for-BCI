using UnityEngine;

namespace Neuralife.Wheelchair
{
    // Desktop drive poses baked from Game04 Elena Open/Close. No XR hand authority.
    public sealed class SeatedDriver
    {
        readonly Transform left, right, hand, handle;
        readonly Vector3 handRest, handleRest;
        readonly Transform axle;

        public SeatedDriver(Transform axle)
        {
            this.axle = axle;
            var chair = Object.Instantiate(Resources.Load<GameObject>("RehabChair"), axle, false);
            var hands = Object.Instantiate(Resources.Load<GameObject>("ElenaDriveHands"), axle, false);
            chair.transform.localRotation = Quaternion.Euler(0,180,0) * chair.transform.localRotation;
            hands.transform.localRotation = Quaternion.Euler(0,180,0) * hands.transform.localRotation;
            Transform Part(GameObject model,string name)
            {
                foreach(var t in model.GetComponentsInChildren<Transform>())
                    if (t.name == name) return t;
                throw new System.InvalidOperationException("Missing seated rig node "+name);
            }
            left = Part(chair,"DriveWheel_L");
            right = Part(chair,"DriveWheel_R");
            handle = Part(chair,"JoystickHandle");
            hand = Part(hands,"Elena_R");
            handRest = axle.InverseTransformPoint(hand.position);
            handleRest = axle.InverseTransformPoint(handle.position);
            var skin = new Material(Shader.Find("Standard")) {
                mainTexture = Resources.Load<Texture2D>("ElenaHand_BaseColor")
            };
            skin.SetFloat("_Glossiness",.24f);
            foreach (var renderer in hands.GetComponentsInChildren<Renderer>()) renderer.sharedMaterial = skin;
        }

        public void Steer(Vector2 command)
        {
            // Short-travel parallel stick. The palm slides on the arm pad with the handle.
            var offset = new Vector3(command.x,0,command.y)*.007f;
            handle.position = axle.TransformPoint(handleRest+offset);
            hand.position = axle.TransformPoint(handRest+offset);
        }

        public void Roll(Vector2 radians)
        {
            left.Rotate(axle.right,radians.x*Mathf.Rad2Deg,Space.World);
            right.Rotate(axle.right,radians.y*Mathf.Rad2Deg,Space.World);
        }
    }
}
